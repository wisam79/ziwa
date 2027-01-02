using Xunit;
using Ziwa.App.Services;
using Ziwa.Application.Abstractions;

namespace Ziwa.App.Tests;

public sealed class CrashBoundaryHeadlessTests
{
    [Fact]
    public void Report_LogsAndNotifiesWithoutEscaping()
    {
        var logger = new RecordingLogger();
        string? notification = null;
        using var boundary = new AppCrashBoundary(logger, message => notification = message);

        boundary.Report(new InvalidOperationException("boom"), "Test");

        Assert.Single(logger.Errors);
        Assert.Contains("InvalidOperationException", logger.Errors[0], StringComparison.Ordinal);
        Assert.NotNull(notification);
    }

    [Fact]
    public void FailingNotification_FallsBackToDiskAndDoesNotEscape()
    {
        var logger = new RecordingLogger();
        string fallbackDirectory = Path.Combine(Path.GetTempPath(), "ziwa-crash-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var boundary = new AppCrashBoundary(
                logger,
                _ => throw new InvalidOperationException("notification failed"),
                fallbackDirectory);

            boundary.Report(new InvalidOperationException("boom"), "Test");

            string fallbackPath = Path.Combine(fallbackDirectory, "ziwa-crash.log");
            Assert.True(File.Exists(fallbackPath));
            Assert.Contains("boom", File.ReadAllText(fallbackPath), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(fallbackDirectory))
            {
                Directory.Delete(fallbackDirectory, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailingLogger_StillNotifiesOnceEvenWhenFallbackFails(bool writable)
    {
        var root = Directory.CreateTempSubdirectory("ziwa-logging-");
        try
        {
            string fallback = Path.Combine(root.FullName, "fallback");
            if (!writable) { File.WriteAllText(fallback, "blocked"); }
            var messages = new List<string>();
            using var boundary = new AppCrashBoundary(new RecordingLogger(fail: true), messages.Add, fallback);
            boundary.Report(new InvalidOperationException("boom"), "Test");
            string message = Assert.Single(messages);
            Assert.DoesNotContain("boom", message);
            Assert.DoesNotContain("سُجّلت", message);
            Assert.Equal(writable, File.Exists(Path.Combine(fallback, "ziwa-crash.log")));
        }
        finally { root.Delete(true); }
    }

    private sealed class RecordingLogger(bool fail = false) : IStructuredAppLogger
    {
        public List<string> Errors { get; } = [];

        public string LogDirectory => string.Empty;

        public void LogInfo(string category, string message)
        {
        }

        public void LogWarning(string category, string message)
        {
        }

        public void LogError(string category, string message, Exception? exception = null)
        {
            if (fail) { throw new IOException("logging failed"); }
            Errors.Add(message);
        }

        public Task<string> ExportSanitizedSupportLogsAsync(
            string destinationZipPath,
            CancellationToken cancellationToken = default) => Task.FromResult(destinationZipPath);
    }
}
