using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Ziwa.App.Services;
using Ziwa.App.ViewModels;
using Ziwa.App.Views;
using Ziwa.Application.Interaction;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Models;
using Ziwa.Domain.Platform;
using Ziwa.Domain.Primitives;
using Ziwa.Infrastructure.DependencyInjection;

namespace Ziwa.App.Tests;

public sealed class VectorRichTextAndUpdateHeadlessTests
{
    [AvaloniaFact]
    public async Task PathfinderDieCutRichTextAndDeltaBadge_WorkEndToEndInMainWindow()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-vec-rtk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var services = new ServiceCollection();
            services.AddZiwaCoreServices(new ProjectStorageOptions(tempRoot));
            services.AddSingleton<IProjectDialogs>(new AvaloniaProjectDialogs());
            services.AddSingleton<ProjectWorkspace>();
            services.AddTransient<MainWindowViewModel>();
            using ServiceProvider sp = services.BuildServiceProvider();

            MainWindowViewModel vm = sp.GetRequiredService<MainWindowViewModel>();
            var window = new MainWindow { DataContext = vm };
            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();

                // 1. Pathfinder Boolean Union on two overlapping shapes
                var shapeA = new ShapeNode(NodeId.New(), "A", new RectMm(10, 10, 30, 30), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.Black));
                var shapeB = new ShapeNode(NodeId.New(), "B", new RectMm(25, 10, 30, 30), ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.Black));
                vm.Session.ApplyCommand("Add Shapes", doc => FreeformSceneOperations.AddNode(FreeformSceneOperations.AddNode(doc, shapeA), shapeB));
                vm.Session.SetSelection([shapeA.Id, shapeB.Id]);
                Dispatcher.UIThread.RunJobs();

                Assert.True(vm.CanPerformShapeBoolean);
                await vm.BooleanUnionShapesCommand.ExecuteAsync(null);
                Dispatcher.UIThread.RunJobs();

                ShapeNode unionResult = Assert.IsType<ShapeNode>(Assert.Single(vm.ActivePage.Nodes));
                Assert.Equal(ShapeKind.CustomPath, unionResult.Kind);
                Assert.InRange(unionResult.BoundsMm.Width, 44.5, 45.5);

                // 2. Die-Cut contour generation behind the selected shape
                Assert.True(vm.CanCreateDieCutContour);
                vm.DieCutOffsetMm = 2.5;
                await vm.CreateDieCutStickerContourCommand.ExecuteAsync(null);
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(2, vm.ActivePage.Nodes.Length);
                ShapeNode dieCut = Assert.IsType<ShapeNode>(vm.ActivePage.Nodes[0]);
                Assert.Equal(ShapeKind.CustomPath, dieCut.Kind);
                Assert.InRange(dieCut.BoundsMm.Width, unionResult.BoundsMm.Width + 4.5, unionResult.BoundsMm.Width + 5.5);

                // 3. Rich Text span styling & clear
                var textNode = new TextNode(NodeId.New(), "عنوان", new RectMm(10, 70, 90, 20), "تصميم رائع", "Cairo", 16, 400, ColorRgba.Black);
                vm.Session.ApplyCommand("Add Text", doc => FreeformSceneOperations.AddNode(doc, textNode));
                vm.Session.SetSelection([textNode.Id]);
                vm.RichRunTargetText = "رائع";
                vm.RichRunColor = Colors.Red;
                vm.RichRunBold = true;
                vm.RichRunUseHighlight = true;
                vm.ApplyRichTextStyleRunCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();

                TextNode styled = Assert.IsType<TextNode>(vm.ActivePage.Nodes.First(n => n.Id == textNode.Id));
                Assert.True(styled.HasRichStyleRuns);
                Assert.True(vm.HasSelectedTextStyleRuns);

                vm.ClearRichTextStyleRunsCommand.Execute(null);
                TextNode cleared = Assert.IsType<TextNode>(vm.ActivePage.Nodes.First(n => n.Id == textNode.Id));
                Assert.False(cleared.HasRichStyleRuns);

                // 4. Velopack delta update badge formatting
                vm.AvailableUpdateInfo = new AppUpdateInfo(
                    HasUpdate: true,
                    CurrentVersion: "1.5.1",
                    LatestVersion: "1.6.0",
                    ReleaseNotes: "Delta",
                    DownloadUrl: "https://github.com/wisam79/ziwa",
                    ExpectedSha256: new string('a', 64),
                    IsDeltaUpdate: true,
                    DownloadSizeBytes: 4L * 1024L * 1024L,
                    EngineName: "Velopack");
                Assert.True(vm.IsDeltaUpdateAvailable);
                Assert.Contains("دلتا", vm.UpdateDeltaBadgeText);
                Assert.Contains("4.0 MB", vm.UpdateDeltaBadgeText);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
