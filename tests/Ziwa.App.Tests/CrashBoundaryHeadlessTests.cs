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
