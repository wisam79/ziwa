using System.Diagnostics;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Ziwa.App.ViewModels;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Application.Printing;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;

namespace Ziwa.App.Tests;

public sealed class SmartPrintImportHeadlessTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [AvaloniaFact]
    public async Task EmptyPage_OnlyPicksWhileOpen_AndCancellingPickerDoesNotEditDocument()
    {
        using var studio = new Studio();
        var vm = studio.Vm;
        ZiwaDocument before = vm.Document;
        Assert.True(vm.CanImportSmartPhotos);
        await vm.ImportSmartPhotosCommand.ExecuteAsync(null);
        Assert.Equal(0, studio.Picks);
        await studio.OpenAsync();
        Assert.Empty(vm.SmartPrintRows);
        Assert.False(vm.CanApplySmartPrint);
        await studio.ImportAsync();
        Assert.Equal(1, studio.Picks);
        Assert.Empty(vm.SmartPrintRows);
        Assert.Empty(vm.SmartImportStatus);
        Assert.False(vm.IsSmartImporting);
        Assert.True(vm.IsSmartPrintOpen);
        Assert.Same(before, vm.Document);
        Assert.Equal(0, vm.Session.UndoCount);
    }

    [AvaloniaFact]
    public async Task MixedFiles_KeepDuplicateRowsAndShowActualStagedPixels_CloseDiscardsEverything()
    {
        using var studio = new Studio();
        var vm = studio.Vm;
        var before = vm.Document;
        int count = studio.Assets.AssetCount;
        await studio.OpenAsync();
        await studio.ImportAsync(studio.Red, studio.Invalid, studio.Red, studio.Missing);
        Assert.Contains("2", vm.SmartImportStatus);
        Assert.Equal(2, vm.SmartPrintRows.Count);
        SmartPrintRow first = vm.SmartPrintRows[0];
        SmartPrintRow second = vm.SmartPrintRows[1];
        Assert.NotEqual(first.Source.Id, second.Source.Id);
        Assert.Equal(first.Source.CurrentAssetId, second.Source.CurrentAssetId);
        Assert.All(vm.SmartPrintRows, row =>
        {
            Assert.True(row.IsImported && row.Included);
            Assert.Equal(row.Source.CurrentAssetId, row.Source.OriginalAssetId);
            row.Pinned = true;
            Assert.False(row.Pinned);
            var thumb = Assert.IsType<SKBitmap>(row.Thumbnail);
            Assert.InRange(Math.Max(thumb.Width, thumb.Height), 1, 96);
            Assert.Equal(SKColors.Red, thumb.GetPixel(0, 0));
        });
        Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);
        Assert.Contains(Assert.IsType<SKBitmap>(vm.SmartPreviewBitmap).Pixels,
            color => color.Red > 220 && color.Green < 40 && color.Blue < 40);
        Assert.Equal(count, studio.Assets.AssetCount);
        Assert.False(studio.Assets.TryGetMetadata(first.Source.CurrentAssetId, out _));
        Assert.Same(before, vm.Document);
        var bitmap = first.Thumbnail!;
        vm.CloseSmartPrintCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(first.Thumbnail);
        Assert.Null(second.Thumbnail);
        Assert.Equal(IntPtr.Zero, bitmap.Handle);
        Assert.Empty(vm.SmartImportStatus);
        Assert.Equal(count, studio.Assets.AssetCount);
        Assert.Equal(0, vm.Session.UndoCount);
        await studio.OpenAsync();
        Assert.Empty(vm.SmartPrintRows);
    }

    [AvaloniaFact]
    public async Task Apply_PromotesOnlyChosenOriginal_AndOneUndoRedoKeepsItRenderable()
    {
        using var studio = new Studio();
        var vm = studio.Vm;
        var before = vm.Document;
        int count = studio.Assets.AssetCount;
        await studio.OpenAsync();
        await studio.ImportAsync(studio.Red, studio.Blue);
        var chosen = vm.SmartPrintRows[0];
        var excluded = vm.SmartPrintRows[1];
        excluded.Included = false;
        chosen.Copies = 2;
        await UntilAsync(() => !vm.IsSmartPlanning);
        Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);
        File.Delete(studio.Red); // Apply must use the captured bytes, not re-read a path.
        vm.ApplySmartPrintCommand.Execute(null);
        Assert.False(vm.IsSmartPrintOpen);
        Assert.Equal(count + 1, studio.Assets.AssetCount);
        Assert.False(studio.Assets.TryGetMetadata(excluded.Source.CurrentAssetId, out _));
        Assert.True(studio.Assets.TryGetEncodedBytes(chosen.Source.CurrentAssetId, out byte[]? bytes));
        Assert.Equal(studio.RedBytes, bytes);
        Assert.Equal(1, vm.Session.UndoCount);
        var applied = vm.Document;
        Assert.Same(before.ActivePage, applied.Pages[0]);
        var photos = applied.Pages.Skip(1).SelectMany(p => p.Nodes.OfType<ImageNode>()).ToArray();
        Assert.Equal(2, photos.Length);
        Assert.All(photos, photo => Assert.Equal(chosen.Source.CurrentAssetId, photo.OriginalAssetId));
        Assert.True(vm.Session.Undo());
        Assert.Same(before, vm.Document);
        Assert.True(vm.Session.Redo());
        Assert.Same(applied, vm.Document);
        using AssetImageLease lease = vm.SceneRenderer.AcquirePreviewImage(photos[0].CurrentAssetId);
        Assert.NotNull(lease.Image);
    }

    [AvaloniaFact]
    public async Task ExistingPageThumbnail_AndReimportReuseSharedOriginalThroughCancelAndApply()
    {
        using var studio = new Studio(withPhoto: true);
        var vm = studio.Vm;
        int count = studio.Assets.AssetCount;
        await studio.OpenAsync();
        var original = Assert.Single(vm.SmartPrintRows);
        Assert.False(original.IsImported);
        await UntilAsync(() => original.Thumbnail is not null);
        Assert.Equal(SKColors.Red, original.Thumbnail!.GetPixel(0, 0));
        await studio.ImportAsync(studio.Red);
        Assert.Equal(original.Source.CurrentAssetId, vm.SmartPrintRows[1].Source.CurrentAssetId);
        vm.CloseSmartPrintCommand.Execute(null);
        Assert.Null(original.Thumbnail);
        Assert.True(studio.Assets.TryGetMetadata(original.Source.CurrentAssetId, out _));
        await studio.OpenAsync();
        await studio.ImportAsync(studio.Red);
        Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);
        vm.ApplySmartPrintCommand.Execute(null);
        Assert.Equal(count, studio.Assets.AssetCount);
        Assert.Equal(1, vm.Session.UndoCount);
        Assert.True(studio.Assets.TryGetEncodedBytes(original.Source.CurrentAssetId, out byte[]? bytes));
        Assert.Equal(studio.RedBytes, bytes);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelDuringSecondFile_DropsPartialBatchAndCannotPolluteReopenedDialog(bool reopen)
    {
        using var studio = new Studio();
        var vm = studio.Vm;
        var before = vm.Document;
        int count = studio.Assets.AssetCount;
        await studio.OpenAsync();
        studio.Reader.PauseAt = studio.Blue;
        Task pending = studio.ImportAsync(studio.Red, studio.Blue);
        await studio.Reader.Waiting.Task.WaitAsync(Timeout);
        Assert.True(vm.IsSmartImporting);
        Assert.False(vm.CanApplySmartPrint);
        Assert.Empty(vm.SmartPrintRows);
        if (reopen)
        {
            vm.CloseSmartPrintCommand.Execute(null);
            await studio.OpenAsync();
        }
        else
        {
            Assert.True(vm.ImportSmartPhotosCancelCommand.CanExecute(null));
            vm.ImportSmartPhotosCancelCommand.Execute(null);
        }
        studio.Reader.Resume.TrySetResult(true);
        await pending;
        Assert.False(vm.IsSmartImporting);
        Assert.True(vm.IsSmartPrintOpen);
        Assert.Empty(vm.SmartPrintRows);
        Assert.Empty(vm.SmartImportStatus);
        Assert.Equal(count, studio.Assets.AssetCount);
        Assert.Same(before, vm.Document);
        Assert.Equal(0, vm.Session.UndoCount);
        await studio.ImportAsync(studio.Red);
        Assert.Single(vm.SmartPrintRows);
        Assert.True(vm.CanApplySmartPrint, vm.SmartErrorText);
    }

    [AvaloniaFact]
    public async Task PageReplacementDuringImport_RejectsLateResult()
    {
        using var studio = new Studio();
        var vm = studio.Vm;
        int count = studio.Assets.AssetCount;
        await studio.OpenAsync();
        studio.Reader.PauseAt = studio.Red;
        Task pending = studio.ImportAsync(studio.Red);
        await studio.Reader.Waiting.Task.WaitAsync(Timeout);
        vm.Session.ReplaceDocument(vm.Document with { Pages = [vm.ActivePage with { Id = PageId.New() }] });
        var replacement = vm.Document;
        studio.Reader.Resume.TrySetResult(true);
        await pending;
        Assert.False(vm.IsSmartPrintOpen);
        Assert.Empty(vm.SmartPrintRows);
        Assert.Equal(count, studio.Assets.AssetCount);
        Assert.Same(replacement, vm.Document);
    }

    [Fact]
    public void Stage_BoundsUniqueBytesAndPreflightsEntirePromotion()
    {
        using var store = new AssetStore();
        byte[] red = Png(SKColors.Red);
        using var stage = store.CreateStage(red.Length);
        AssetId id = stage.RegisterAsset(red);
        Assert.Equal(id, stage.RegisterAsset(red));
        Assert.Throws<InvalidDataException>(() => stage.RegisterAsset(Png(SKColors.Blue)));
        Assert.Throws<InvalidOperationException>(() => stage.Promote([id, new AssetId("absent")]));
        Assert.Equal(0, store.AssetCount);
        stage.Promote([id, id]);
        Assert.Equal(1, store.AssetCount);
    }

    private static async Task UntilAsync(Func<bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            Assert.True(timer.Elapsed < Timeout, "Smart print did not settle.");
            await Task.Delay(15);
        }
    }

    private static byte[] Png(SKColor color)
    {
        using var bmp = new SKBitmap(240, 160);
        bmp.Erase(color);
        using SKData data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private sealed class PausingReader(IImageAssetImporter importer) : IImageAssetImporter, IImageFileReader
    {
        public string? PauseAt { get; set; }
        public TaskCompletionSource<bool> Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<AssetId> ImportImageFileAsync(string filePath, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Smart print must not register regular imports.");

        public async Task<(string Name, ReadOnlyMemory<byte> Bytes)> ReadImageFileAsync(
            string filePath, CancellationToken cancellationToken)
        {
            var file = await ((IImageFileReader)importer).ReadImageFileAsync(filePath, cancellationToken);
            if (filePath == PauseAt)
            {
                Waiting.TrySetResult(true);
                await Resume.Task; // Intentionally disregard cancellation to exercise stale completion.
            }
            return file;
        }
    }

    private sealed class Studio : IProjectDialogs, IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ziwa-smart-import-");
        private readonly ServiceProvider _services;
        private string[] _paths = [];
        public int Picks { get; private set; }
        public byte[] RedBytes { get; } = Png(SKColors.Red);
        public string Red => Path.Combine(_root.FullName, "red.png");
        public string Blue => Path.Combine(_root.FullName, "blue.png");
        public string Invalid => Path.Combine(_root.FullName, "invalid.png");
        public string Missing => Path.Combine(_root.FullName, "missing.jpg");
        public MainWindowViewModel Vm { get; }
        public PausingReader Reader { get; }
        public AssetStore Assets { get; }

        public Studio(bool withPhoto = false)
        {
            File.WriteAllBytes(Red, RedBytes);
            File.WriteAllBytes(Blue, Png(SKColors.Blue));
            File.WriteAllText(Invalid, "not an image");
            _services = Bootstrapper.BuildServiceProvider(dialogs: this, useShowcaseDocument: true);
            Assets = _services.GetRequiredService<AssetStore>();
            Reader = new PausingReader(_services.GetRequiredService<IImageAssetImporter>());
            var session = _services.GetRequiredService<DocumentSession>();
            var page = new PageModel(PageId.New(), "A4", 210, 297, 0, 0, new SolidBackground(ColorRgba.White), []);
            if (withPhoto)
            {
                AssetId id = Assets.RegisterAsset(RedBytes);
                page = page with { Nodes = [new ImageNode(NodeId.New(), "صورة", new RectMm(15, 20, 45, 30), id, id, CropSpec.Identity)] };
            }
            session.ReplaceDocument(session.CommittedDocument with { Pages = [page], ActivePageIndex = 0 });
            var printer = new VirtualPrintSpoolerCore(_services.GetRequiredService<IPrintPageRasterizer>());
            Vm = ActivatorUtilities.CreateInstance<MainWindowViewModel>(_services, printer, Reader);
        }

        public async Task OpenAsync()
        {
            Assert.True(Vm.CanOpenSmartPrint);
            await Vm.OpenSmartPrintCommand.ExecuteAsync(null).WaitAsync(Timeout);
            Assert.True(Vm.IsSmartPrintOpen);
        }

        public Task ImportAsync(params string[] paths)
        {
            _paths = paths;
            return Vm.ImportSmartPhotosCommand.ExecuteAsync(null).WaitAsync(Timeout);
        }

        public Task<IReadOnlyList<string>> PickOpenImagesAsync(CancellationToken cancellationToken)
        {
            Picks++;
            return Task.FromResult<IReadOnlyList<string>>(_paths);
        }

        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Dispose()
        {
            Reader.Resume.TrySetResult(true);
            Vm.Dispose();
            _services.Dispose();
            _root.Delete(recursive: true);
        }
    }
}
