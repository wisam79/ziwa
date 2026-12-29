using Microsoft.ML.OnnxRuntime;

namespace Ziwa.Infrastructure.Ai;

internal sealed class OnnxSessionHost : IDisposable
{
    private readonly Func<string?> _resolveExternalPath;
    private readonly Func<SessionOptions, InferenceSession?> _createFallbackSession;
    private readonly GraphOptimizationLevel _optimizationLevel;
    private readonly bool _swallowExternalLoadErrors;
    private readonly ReaderWriterLockSlim _sessionLock = new();
    private InferenceSession? _fallbackSession;
    private bool _fallbackAttempted;
    private InferenceSession? _externalSession;
    private string? _externalSessionPath;
    private bool _disposed;

    public OnnxSessionHost(
        Func<string?> resolveExternalPath,
        Func<SessionOptions, InferenceSession?> createFallbackSession,
        GraphOptimizationLevel optimizationLevel = GraphOptimizationLevel.ORT_ENABLE_BASIC,
        bool swallowExternalLoadErrors = false)
    {
        _resolveExternalPath = resolveExternalPath;
        _createFallbackSession = createFallbackSession;
        _optimizationLevel = optimizationLevel;
        _swallowExternalLoadErrors = swallowExternalLoadErrors;
    }

    public T ExecuteWithSession<T>(Func<InferenceSession?, bool, T> action)
    {
        EnsureSessionReady();
        _sessionLock.EnterReadLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            string? externalPath = _resolveExternalPath();
            bool usedExternal = _externalSession is not null &&
                !string.IsNullOrWhiteSpace(externalPath) &&
                string.Equals(_externalSessionPath, externalPath, StringComparison.Ordinal);
            InferenceSession? session = usedExternal ? _externalSession : _fallbackSession;
            return action(session, usedExternal);
        }
        finally
        {
            _sessionLock.ExitReadLock();
        }
    }

    public static IDisposableReadOnlyCollection<DisposableNamedOnnxValue> RunWithCancellation(
        InferenceSession session,
        IReadOnlyCollection<NamedOnnxValue> inputs,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var runOptions = new RunOptions();
        using CancellationTokenRegistration cancelReg = cancellationToken.Register(() =>
        {
            try
            {
                runOptions.Terminate = true;
            }
            catch (ObjectDisposedException)
            {
            }
        });

        try
        {
            IDisposableReadOnlyCollection<DisposableNamedOnnxValue> outputs = session.Run(
                inputs,
                session.OutputMetadata.Keys.ToArray(),
                runOptions);
            if (cancellationToken.IsCancellationRequested)
            {
                outputs.Dispose();
                throw new OperationCanceledException(cancellationToken);
            }

            return outputs;
        }
        catch (OnnxRuntimeException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private void EnsureSessionReady()
    {
        string? externalPath = _resolveExternalPath();
        bool externalExists = !string.IsNullOrWhiteSpace(externalPath) && File.Exists(externalPath);

        _sessionLock.EnterReadLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (externalExists
                ? _externalSession is not null && string.Equals(_externalSessionPath, externalPath, StringComparison.Ordinal)
                : _fallbackAttempted)
            {
                return;
            }
        }
        finally
        {
            _sessionLock.ExitReadLock();
        }

        _sessionLock.EnterWriteLock();
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (externalExists && externalPath is not null)
            {
                if (_externalSession is null || !string.Equals(_externalSessionPath, externalPath, StringComparison.Ordinal))
                {
                    _externalSession?.Dispose();
                    _externalSession = null;
                    try
                    {
                        using SessionOptions opts = CreateSessionOptions();
                        _externalSession = new InferenceSession(externalPath, opts);
                        _externalSessionPath = externalPath;
                    }
                    catch when (_swallowExternalLoadErrors)
                    {
                        _externalSessionPath = null;
                    }
                }

                if (_externalSession is not null || !_swallowExternalLoadErrors)
                {
                    return;
                }
            }

            if (!_fallbackAttempted)
            {
                _fallbackAttempted = true;
                using SessionOptions opts = CreateSessionOptions();
                _fallbackSession = _createFallbackSession(opts);
            }
        }
        finally
        {
            _sessionLock.ExitWriteLock();
        }
    }

    private SessionOptions CreateSessionOptions() =>
        new()
        {
            GraphOptimizationLevel = _optimizationLevel,
            InterOpNumThreads = 1,
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
        };

    public void Dispose()
    {
        _sessionLock.EnterWriteLock();
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _fallbackSession?.Dispose();
            _fallbackSession = null;
            _externalSession?.Dispose();
            _externalSession = null;
            _externalSessionPath = null;
        }
        finally
        {
            _sessionLock.ExitWriteLock();
        }
    }
}
