using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Ziwa.Application.Persistence;

namespace Ziwa.App.Services;

public sealed class AvaloniaProjectDialogs : IProjectDialogs
{
    private static readonly FilePickerFileType ProjectType = new("مشروع Ziwa") { Patterns = ["*.ziwa"] };
    private static readonly FilePickerFileType BackupType = new("نسخة مكتبة Ziwa") { Patterns = ["*.ziwabackup"] };
    private static readonly FilePickerFileType ImageType = new("صور نقطية") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"] };
    private static readonly FilePickerFileType SupportZipType = new("أرشيف سجلات الدعم") { Patterns = ["*.zip"] };
    private static readonly FilePickerFileType IccProfileType = new("ملف تعريف ألوان ICC") { Patterns = ["*.icc", "*.icm"] };
    public Window? Owner { get; set; }

    public bool CanPickExportSavePath => Owner?.StorageProvider is { CanSave: true };
    public bool HasClipboardAccess => Owner?.Clipboard is not null;

    public Task<string?> PickSaveExportAsync(string suggestedFileName, string extension, string fileTypeLabel, CancellationToken cancellationToken = default) =>
        PickSaveAsync(
            "تصدير الملف",
            suggestedFileName,
            extension,
            new FilePickerFileType(fileTypeLabel) { Patterns = [$"*.{extension}"] },
            cancellationToken);

    public Task<string?> PickOpenIccProfileAsync(CancellationToken cancellationToken = default) =>
        PickOpenAsync("اختيار ملف تعريف ألوان ICC", IccProfileType, cancellationToken);

    public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken = default) =>
        PickOpenAsync("فتح مشروع", ProjectType, cancellationToken);

    public Task<string?> PickOpenImageAsync(CancellationToken cancellationToken = default) =>
        PickOpenAsync("إدراج صورة", ImageType, cancellationToken);

    public async Task<IReadOnlyList<string>> PickOpenImagesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Owner?.StorageProvider is not { CanOpen: true } provider)
        {
            return [];
        }

        IReadOnlyList<IStorageFile> files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "إدراج صور",
            AllowMultiple = true,
            FileTypeFilter = [ImageType],
        });
        cancellationToken.ThrowIfCancellationRequested();
        return files
            .Select(static f => f.TryGetLocalPath())
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Select(static p => p!)
            .ToArray();
    }

    public async Task TrySetClipboardTextAsync(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Owner?.Clipboard is { } clipboard && !string.IsNullOrEmpty(text))
        {
            await ClipboardExtensions.SetTextAsync(clipboard, text);
        }
    }

    public async Task<ClipboardPasteData?> TryReadClipboardPasteDataAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Owner?.Clipboard is not { } clipboard)
        {
            return null;
        }

        string? text = await ClipboardExtensions.TryGetTextAsync(clipboard);
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.IsNullOrWhiteSpace(text) && text.Contains("ZiwaClipboardV1", StringComparison.Ordinal))
        {
            return new ClipboardPasteData(text, null, null);
        }

        using Avalonia.Media.Imaging.Bitmap? bitmap = await ClipboardExtensions.TryGetBitmapAsync(clipboard);
        cancellationToken.ThrowIfCancellationRequested();
        if (bitmap is not null)
        {
            using var ms = new MemoryStream();
            bitmap.Save(ms);
            return new ClipboardPasteData(null, ms.ToArray(), null);
        }

        IStorageItem[]? files = await ClipboardExtensions.TryGetFilesAsync(clipboard);
        cancellationToken.ThrowIfCancellationRequested();
        if (files is { Length: > 0 })
        {
            string[] paths = files
                .Select(static f => f.TryGetLocalPath())
                .Where(static p => !string.IsNullOrWhiteSpace(p))
                .Select(static p => p!)
                .ToArray();
            if (paths.Length > 0)
            {
                return new ClipboardPasteData(null, null, paths);
            }
        }

        return null;
    }

    public Task<string?> PickSaveSupportLogsAsync(CancellationToken cancellationToken = default) =>
        PickSaveAsync("تصدير سجلات الدعم الفني", $"ziwa-support-logs-{DateTime.UtcNow:yyyyMMdd}.zip", "zip", SupportZipType, cancellationToken);

    public Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken = default)
    {
        string suggestedFileName = "project.ziwa";
        if (!string.IsNullOrWhiteSpace(currentPath))
        {
            string fileName = Path.GetFileName(currentPath);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                suggestedFileName = fileName;
            }
        }
        else if (!string.IsNullOrWhiteSpace(title))
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string sanitized = new string(title.Trim().Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
            if (!string.IsNullOrWhiteSpace(sanitized))
            {
                suggestedFileName = sanitized.EndsWith(".ziwa", StringComparison.OrdinalIgnoreCase)
                    ? sanitized
                    : $"{sanitized}.ziwa";
            }
        }

        return PickSaveAsync("حفظ مشروع باسم", suggestedFileName, "ziwa", ProjectType, cancellationToken);
    }

    public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken = default) =>
        PickOpenAsync("استيراد نسخة احتياطية", BackupType, cancellationToken);

    public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken = default) =>
        PickSaveAsync("تصدير نسخة احتياطية", "library.ziwabackup", "ziwabackup", BackupType, cancellationToken);

    public async Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken = default)
    {
        if (Owner is null) { return UnsavedChangesChoice.Cancel; }
        var dialog = new Window
        {
            Title = "تعديلات غير محفوظة",
            Width = 460,
            Height = 190,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            FlowDirection = Avalonia.Media.FlowDirection.RightToLeft,
            Background = Owner.Background,
            Foreground = Owner.Foreground,
            FontFamily = Owner.FontFamily,
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Left };
        foreach ((string label, UnsavedChangesChoice choice) in new[]
        {
            ("حفظ", UnsavedChangesChoice.Save), ("تجاهل التعديلات", UnsavedChangesChoice.Discard), ("إلغاء", UnsavedChangesChoice.Cancel),
        })
        {
            var button = new Button { Content = label, MinHeight = 36 };
            bool isPrimary = choice == UnsavedChangesChoice.Save;
            button.Classes.Add(isPrimary ? "studioPrimary" : "studioSubtle");
            if (Owner.TryFindResource("ControlCornerRadius", out object? radius) && radius is CornerRadius corners) { button.CornerRadius = corners; }
            string bgKey = isPrimary ? "ZiwaPrimaryActionBrush" : "ZiwaSubtleFillBrush";
            string fgKey = isPrimary ? "ZiwaOnPrimaryActionBrush" : "ZiwaPrimaryTextBrush";
            if (Owner.TryFindResource(bgKey, out object? fill)) { button.Background = fill as Avalonia.Media.IBrush; }
            if (Owner.TryFindResource(fgKey, out object? text)) { button.Foreground = text as Avalonia.Media.IBrush; }
            AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, label);
            button.Click += (_, _) => dialog.Close(choice);
            buttons.Children.Add(button);
        }

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 24,
            Children = { new TextBlock { Text = "توجد تعديلات غير محفوظة. هل تريد حفظها قبل المتابعة؟", TextWrapping = Avalonia.Media.TextWrapping.Wrap }, buttons },
        };
        using CancellationTokenRegistration registration = cancellationToken.Register(() =>
            Avalonia.Threading.Dispatcher.UIThread.Post(() => dialog.Close(UnsavedChangesChoice.Cancel)));
        UnsavedChangesChoice result = await dialog.ShowDialog<UnsavedChangesChoice>(Owner);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    private async Task<string?> PickOpenAsync(string title, FilePickerFileType type, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Owner?.StorageProvider is not { CanOpen: true } provider) { return null; }
        IReadOnlyList<IStorageFile> files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [type],
        });
        ct.ThrowIfCancellationRequested();
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickSaveAsync(string title, string name, string extension, FilePickerFileType type, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (Owner?.StorageProvider is not { CanSave: true } provider) { return null; }
        IStorageFile? file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = name,
            DefaultExtension = extension,
            FileTypeChoices = [type],
            ShowOverwritePrompt = true,
        });
        ct.ThrowIfCancellationRequested();
        return file?.TryGetLocalPath();
    }
}
