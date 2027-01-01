using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Controls;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Bridge;
using Ziwa.Domain.Platform;
using Ziwa.Infrastructure.DependencyInjection;

namespace Ziwa.App.Tests;

public sealed class SupportSurfacePolishHeadlessTests
{
    [AvaloniaFact]
    public void Account_LabelsEveryInputAndKeepsRecoveryActionsInView()
    {
        using var fixture = new OfflineDialog(new AccountLicenseView());
        var view = Assert.IsType<AccountLicenseView>(fixture.Window.Content);
        foreach (string name in new[]
        {
            "AccountNameTextBox", "AccountEmailTextBox", "LoginPasswordTextBox", "RegisterPasswordTextBox",
            "VerifyOtpTextBox", "RecoveryOtpTextBox", "RecoveryNewPasswordTextBox", "LicenseKeyTextBox",
        })
        {
            var input = Assert.IsType<TextBox>(view.FindControl<TextBox>(name));
            Assert.Matches("[ا-ي]", AutomationProperties.GetName(input) ?? string.Empty);
            Assert.NotNull(ToolTip.GetTip(input));
            if (name is "AccountEmailTextBox" or "VerifyOtpTextBox" or "RecoveryOtpTextBox" or "LicenseKeyTextBox")
            {
                Assert.Equal(FlowDirection.LeftToRight, input.FlowDirection);
            }
        }

        fixture.Model.SelectRecoverPasswordFlowCommand.Execute(null);
        fixture.Layout();
        var body = fixture.Find<ScrollViewer>("PART_BodyScroll");
        AssertInside(fixture.Find<TextBox>("RecoveryOtpTextBox"), body);
        AssertInside(fixture.Find<Button>("RequestRecoveryButton"), body);
        AssertInside(fixture.Find<Button>("SubmitPasswordRecoveryButton"), body);
    }

    [AvaloniaFact]
    public async Task Phone_LeavesQrCopyAndStopVisibleWithLongDeviceNameAndUrl()
    {
        using var fixture = new OfflineDialog(new PhoneBridgeView());
        await fixture.Model.OpenPhoneBridgeDialogCommand.ExecuteAsync(null);
        fixture.Layout();
        var body = fixture.Find<ScrollViewer>("PART_BodyScroll");
        var qr = fixture.Find<SkiaBitmapPreviewControl>("PhoneBridgeQrPreview");
        var url = fixture.Find<TextBox>("PhoneBridgeUrlTextBox");
        Assert.NotNull(qr.PreviewBitmap);
        Assert.Equal(FlowDirection.LeftToRight, qr.FlowDirection);
        Assert.Equal(qr.Bounds.Width, qr.Bounds.Height);
        Assert.True(qr.Bounds.Width >= 200);
        AssertInside(qr, body);
        Assert.Equal(FlowDirection.LeftToRight, url.FlowDirection);
        Assert.True(url.IsReadOnly);
        Assert.Matches("[ا-ي]", AutomationProperties.GetName(url) ?? string.Empty);
        Rect field = AssertInside(url, body);
        Rect copy = AssertInside(fixture.Find<Button>("CopyPhoneBridgeUrlButton"), body);
        Rect stop = AssertInside(fixture.Find<Button>("StopPhoneBridgeButton"), body);
        Assert.False(field.Intersects(copy));
        Assert.False(copy.Intersects(stop));
    }

    [AvaloniaFact]
    public void Update_LongReleaseNotesKeepActionsInTheFooter()
    {
        using var fixture = new OfflineDialog(new AppUpdateView());
        fixture.Model.AvailableUpdateInfo = new AppUpdateInfo(
            HasUpdate: true, CurrentVersion: "1.0.0", LatestVersion: "1.2.3",
            ReleaseNotes: string.Join("\n", Enumerable.Repeat("تحسينات الطباعة والتحرير وتصدير المشاريع", 20)),
            DownloadUrl: "https://example.invalid/update", ExpectedSha256: new string('a', 64));
        fixture.Layout();
        Assert.True(fixture.Find<TextBlock>("UpdateReleaseNotesTextBlock").IsEffectivelyVisible);
        var footer = fixture.Find<Border>("PART_Footer");
        AssertInside(footer, fixture.Find<Border>("PART_DialogCard"));
        Rect check = AssertInside(fixture.Find<Button>("CheckUpdatesButton"), footer);
        Rect download = AssertInside(fixture.Find<Button>("DownloadVerifyUpdateButton"), footer);
        Rect logs = AssertInside(fixture.Find<Button>("ExportSupportLogsDialogButton"), footer);
        Assert.False(check.Intersects(download));
        Assert.False(download.Intersects(logs));
    }

    private static Rect AssertInside(Control control, Control owner)
    {
        Assert.True(control.IsEffectivelyVisible, control.Name);
        Point start = control.TranslatePoint(default, owner)!.Value;
        Point end = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), owner)!.Value;
        Rect bounds = new Rect(start, end).Normalize();
        Assert.True(bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -1 && bounds.Top >= -1 &&
                    bounds.Right <= owner.Bounds.Width + 1 && bounds.Bottom <= owner.Bounds.Height + 1,
            $"{control.Name}: {bounds} outside {owner.Name}: {owner.Bounds.Size}");
        return bounds;
    }

    private sealed class OfflineDialog : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ziwa-support-");
        private readonly ServiceProvider _services;

        public OfflineDialog(UserControl view)
        {
            var services = new ServiceCollection();
            services.AddZiwaCoreServices(new ProjectStorageOptions(_root.FullName));
            services.AddSingleton<IProjectDialogs>(new AvaloniaProjectDialogs());
            services.AddSingleton<ProjectWorkspace>();
            services.AddSingleton<IPhoneBridgeService>(new PairedPhone());
            services.AddTransient<MainWindowViewModel>();
            _services = services.BuildServiceProvider();
            Model = _services.GetRequiredService<MainWindowViewModel>();
            // Reserve space for the title bar of the minimum 960 × 640 workspace.
            Window = new Window { Width = 960, Height = 600, DataContext = Model, Content = view };
            Window.Show();
            Layout();
        }

        public MainWindowViewModel Model { get; }
        public Window Window { get; }

        public T Find<T>(string name) where T : Control =>
            Assert.Single(Window.GetVisualDescendants().OfType<T>(), control => control.Name == name);

        public void Layout()
        {
            Window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Window.UpdateLayout();
        }

        public void Dispose()
        {
            Window.Close();
            _services.Dispose();
            _root.Delete(recursive: true);
        }
    }

    private sealed class PairedPhone : IPhoneBridgeService
    {
        public event Action<PhoneBridgeStatus>? StatusChanged { add { } remove { } }
        public event Action<string>? DevicePaired { add { } remove { } }
        public event Action<PhoneBridgeReceivedPhoto>? PhotoReceived { add { } remove { } }
        public event Action<string>? CloudErrorOccurred { add { } remove { } }
        public bool BindLoopbackOnly { get; set; } = true;
        public PhoneBridgeStatus CurrentStatus { get; } = PhoneBridgeStatus.Stopped with
        {
            IsRunning = true,
            LocalUrl = "https://example.invalid/cam?token=" + new string('x', 96),
            PairedDevice = "هاتف الاستوديو المخصّص لتصوير المستندات والصور الشخصية",
            ReceivedCount = 12,
            LastReceivedAtText = "10:30",
        };

        public Task<PhoneBridgeStartInfo> StartAsync(CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("The offline fixture must not start a server.");

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
