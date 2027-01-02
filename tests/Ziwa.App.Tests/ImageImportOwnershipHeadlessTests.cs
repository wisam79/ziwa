using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;
using Ziwa.App.ViewModels;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.Tests;

public sealed class ImageImportOwnershipHeadlessTests
{
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReopenedDocumentWithSameIds_RejectsLateImport(bool drop)
    {
        using var studio = new Studio();
        var vm = studio.Vm;
        Task pending = drop ? vm.HandleDroppedPathsAsync([studio.Photo]) : vm.ImportImageCommand.ExecuteAsync(null);
        await studio.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        vm.Session.ReplaceDocument(vm.Document with { Title = "reopened" });
        var reopened = vm.Document;
        studio.Resume.SetResult();
        await pending;
        Assert.Same(reopened, vm.Document);
        Assert.Empty(vm.Session.SelectedNodeIds);
        Assert.False(vm.Session.CanUndo);
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Replacement_RequiresOriginalSelection(bool switchSelection)
    {
        using var studio = new Studio();
        var vm = studio.Vm;
        var before = vm.Document;
        var nodes = vm.ActivePage.Nodes;
        vm.Session.SetSelection([nodes[0].Id]);
        Task pending = vm.ReplaceSelectedPhotoCommand.ExecuteAsync(null);
        await studio.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (switchSelection) { vm.Session.SetSelection([nodes[1].Id]); }
        studio.Resume.SetResult();
        await pending;
        Assert.Equal(nodes[1], vm.ActivePage.Nodes[1]);
        if (!switchSelection)
        {
            Assert.NotEqual(nodes[0], vm.ActivePage.Nodes[0]);
            Assert.Equal(1, vm.Session.UndoCount);
            Assert.True(vm.Session.Undo());
        }
        Assert.Equal(before.ActivePage, vm.ActivePage);
        Assert.False(vm.Session.CanUndo);
    }

    [AvaloniaTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task EmptySlot_RequiresOriginalSelectionAndFillsInOneStep(bool replace, bool switchSlot)
    {
        using var studio = new Studio();
        var vm = studio.Vm;
        vm.Session.ReplaceDocument(QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.IdPhotoSheet4x6));
        var slots = vm.ActivePage.CollageLayout!.Slots;
        Assert.Null(slots[0].AssignedAssetId);
        vm.Session.SelectCollageSlot(slots[0].Id);
        Task pending = replace ? vm.ReplaceSelectedPhotoCommand.ExecuteAsync(null) : vm.ImportImageCommand.ExecuteAsync(null);
        await studio.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (switchSlot) { vm.Session.SelectCollageSlot(slots[1].Id); }
        studio.Resume.SetResult();
        await pending;
        Assert.Equal(switchSlot ? 0 : 1, vm.Session.UndoCount);
        if (!switchSlot)
        {
            Assert.NotNull(vm.ActivePage.CollageLayout!.Slots[0].AssignedAssetId);
            Assert.True(vm.Session.Undo());
        }
        Assert.All(vm.ActivePage.CollageLayout!.Slots, slot => Assert.Null(slot.AssignedAssetId));
    }

    [AvaloniaFact]
    public async Task CancelledDrop_DoesNotApplyLateImage()
    {
        using var studio = new Studio();
        using var cancellation = new CancellationTokenSource();
        var before = studio.Vm.Document;
        Task pending = studio.Vm.HandleDroppedPathsAsync([studio.Photo], ct: cancellation.Token);
        await studio.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        studio.Resume.SetResult();
        await pending;
        Assert.Same(before, studio.Vm.Document);
    }

    private sealed class Studio : IProjectDialogs, IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("ziwa-import-");
        private readonly ServiceProvider _services;
        public string Photo => Path.Combine(_root.FullName, "photo.png");
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public MainWindowViewModel Vm { get; }

        public Studio()
        {
            using var bmp = new SKBitmap(32, 32);
            bmp.Erase(SKColors.Blue);
            using SKData data = bmp.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Photo, data.ToArray());
            _services = Bootstrapper.BuildServiceProvider(dialogs: this, useShowcaseDocument: true);
            Vm = ActivatorUtilities.CreateInstance<MainWindowViewModel>(_services, new Reader(this));
            var image = Vm.ActivePage.Nodes.OfType<ImageNode>().First();
            var page = Vm.ActivePage with { Nodes = [image, image with { Id = NodeId.New() }] };
            Vm.Session.ReplaceDocument(Vm.Document with { Pages = [page], ActivePageIndex = 0 });
        }

        private sealed class Reader(Studio studio) : IImageAssetImporter
        {
            public async Task<AssetId> ImportImageFileAsync(string filePath, CancellationToken cancellationToken)
            {
                var importer = studio._services.GetRequiredService<IImageAssetImporter>();
                AssetId asset = await importer.ImportImageFileAsync(filePath, cancellationToken);
                studio.Started.SetResult();
                await studio.Resume.Task;
                return asset;
            }
        }

        public Task<string?> PickOpenImageAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(Photo);
        public Task<IReadOnlyList<string>> PickOpenImagesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([Photo]);
        public Task<string?> PickOpenProjectAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> PickSaveProjectAsync(string title, string? currentPath, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> PickOpenBackupAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> PickSaveBackupAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<UnsavedChangesChoice> ConfirmUnsavedChangesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public void Dispose()
        {
            Vm.Dispose();
            _services.Dispose();
            _root.Delete(true);
        }
    }
}
