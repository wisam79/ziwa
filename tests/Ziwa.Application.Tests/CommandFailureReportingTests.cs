using Xunit;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Commands;

namespace Ziwa.Application.Tests;

public sealed class CommandFailureReportingTests
{
    [Fact]
    public async Task FailingCommand_IsReportedAndNotPropagated()
    {
        var logger = new RecordingLogger();
        var registry = new CommandRegistry(logger);
        CommandDefinition? failedDefinition = null;
        Exception? capturedException = null;
        registry.CommandFailed += (definition, exception) =>
        {
            failedDefinition = definition;
            capturedException = exception;
        };

        registry.Register(new CommandDefinition(
            new CommandId("test.fail"),
            "أمر فاشل",
            string.Empty,
            "اختبار",
            () => true,
            _ => throw new InvalidOperationException("boom")));

        bool executed = await registry.TryExecuteAsync(new CommandId("test.fail"));

        Assert.False(executed);
        Assert.NotNull(failedDefinition);
        Assert.Equal("test.fail", failedDefinition!.Id.Value);
        Assert.IsType<InvalidOperationException>(capturedException);
        Assert.Contains(logger.Errors, entry => entry.Contains("test.fail", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancelledCommand_IsNotReportedAsFailure()
    {
        var logger = new RecordingLogger();
        var registry = new CommandRegistry(logger);
        int failures = 0;
        registry.CommandFailed += (_, _) => failures++;
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        registry.Register(new CommandDefinition(
            new CommandId("test.cancel"),
            "أمر ملغى",
            string.Empty,
            "اختبار",
            () => true,
            ct => Task.FromCanceled(ct)));

        bool executed = await registry.TryExecuteAsync(new CommandId("test.cancel"), cts.Token);

        Assert.False(executed);
        Assert.Equal(0, failures);
        Assert.Empty(logger.Errors);
    }

    private sealed class RecordingLogger : IStructuredAppLogger
    {
        public List<string> Errors { get; } = [];

        public string LogDirectory => string.Empty;

        public void LogInfo(string category, string message)
        {
        }

        public void LogWarning(string category, string message)
        {
        }

        public void LogError(string category, string message, Exception? exception = null) => Errors.Add(message);

        public Task<string> ExportSanitizedSupportLogsAsync(
            string destinationZipPath,
            CancellationToken cancellationToken = default) => Task.FromResult(destinationZipPath);
    }
}
