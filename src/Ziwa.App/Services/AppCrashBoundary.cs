using Avalonia.Threading;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Platform;

namespace Ziwa.App.Services;

/// <summary>
/// نقطة التقاط واحدة لكل استثناء غير معالج في العملية: تُسجَّل مرة واحدة، تُعرَض للمستخدم،
/// وتُحتوى أخطاء خيط الواجهة حتى لا يضيع عمل المستخدم غير المحفوظ.
/// </summary>
public sealed class AppCrashBoundary : IDisposable
{
    private readonly IStructuredAppLogger? _logger;
    private readonly string? _fallbackLogDirectory;
    private readonly Action<string>? _userNotification;
    private int _installed;
    private int _reporting;

    public AppCrashBoundary(
        IStructuredAppLogger? logger,
        Action<string>? userNotification = null,
        string? fallbackLogDirectory = null)
    {
        _logger = logger;
        _userNotification = userNotification;
        _fallbackLogDirectory = fallbackLogDirectory ?? ResolveFallbackLogDirectory();
    }

    public static AppCrashBoundary? Current { get; private set; }

    public void Install()
    {
        if (Interlocked.Exchange(ref _installed, 1) == 1)
        {
            return;
        }

        Current = this;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;
    }

    /// <summary>يسجّل الاستثناء ويعرض إشعاراً واحداً؛ لا يرمي أبداً.</summary>
    public void Report(Exception exception, string context)
    {
        ArgumentNullException.ThrowIfNull(exception);

        // حارس إعادة الدخول: فشل التسجيل نفسه يجب ألا يفتح حلقة أخطاء لا نهائية.
        if (Interlocked.Exchange(ref _reporting, 1) == 1)
        {
            return;
        }

        try
        {
            try
            {
                string category = string.IsNullOrWhiteSpace(context) ? "Crash" : context.Trim();
                string safeMessage = SensitiveLogRedactor.Redact(
                    $"Unhandled exception {exception.GetType().Name}: {exception.Message}");
                _logger?.LogError(category, safeMessage, exception);
            }
            catch (Exception loggingFailure)
            {
                WriteFallbackLog(exception, loggingFailure);
            }

            _userNotification?.Invoke("حدث خطأ غير متوقع. راجع آخر تعديل واحفظ نسخة من عملك.");
        }
        catch (Exception notificationFailure)
        {
            WriteFallbackLog(exception, notificationFailure);
        }
        finally
        {
            Interlocked.Exchange(ref _reporting, 0);
        }
    }

    private void OnAppDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            Report(exception, "AppDomain");
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        if (e.Exception.Flatten().InnerException is { } exception)
        {
            Report(exception, "BackgroundTask");
        }
    }

    private void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // نُبقي التطبيق حياً: إغلاق مفاجئ وسط تحرير يفقد عمل المستخدم.
        e.Handled = true;
        Report(e.Exception, "UiThread");
    }

    private void WriteFallbackLog(Exception original, Exception loggingFailure)
    {
        try
        {
            if (_fallbackLogDirectory is null)
            {
                return;
            }

            Directory.CreateDirectory(_fallbackLogDirectory);
            string path = Path.Combine(_fallbackLogDirectory, "ziwa-crash.log");
            string entry = string.Join(
                Environment.NewLine,
                $"[{DateTimeOffset.UtcNow:O}] crash-boundary failure: {loggingFailure.GetType().Name}",
                SensitiveLogRedactor.Redact(original.ToString()),
                string.Empty);
            File.AppendAllText(path, entry);
        }
        catch (Exception)
        {
            // لا يوجد مسار آخر متاح: تجاهل بصمت بدل إسقاط العملية أثناء معالجة الخطأ.
        }
    }

    private static string? ResolveFallbackLogDirectory()
    {
        try
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrWhiteSpace(localAppData)
                ? null
                : Path.Combine(localAppData, "ZiwaStudio", "Logs");
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _installed, 0) == 0)
        {
            return;
        }

        AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        Dispatcher.UIThread.UnhandledException -= OnDispatcherUnhandledException;
        if (ReferenceEquals(Current, this))
        {
            Current = null;
        }
    }
}
