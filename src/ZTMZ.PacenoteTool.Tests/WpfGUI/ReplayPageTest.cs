using System.Runtime.ExceptionServices;
using ZTMZ.PacenoteTool.Core;
using System.Windows;
using System.Windows.Controls;
using ZTMZ.PacenoteTool.WpfGUI.Models;
using ZTMZ.PacenoteTool.WpfGUI.Services;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;
using ZTMZ.PacenoteTool.WpfGUI.Views;

namespace ZTMZ.PacenoteTool.Tests.WpfGUI;

public sealed class ReplayPageTest
{
    [Fact]
    public void SetupRejectsMissingOrEmptyFFmpegAndDetectsRepairInPlace()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            Assert.False(ReplayFFmpegInstaller.IsConfigured(""));
            Assert.False(ReplayFFmpegInstaller.IsConfigured("invalid\\path\0"));
            Assert.False(ReplayFFmpegInstaller.IsConfigured(folder.FullName));
            var file = Path.Combine(folder.FullName, "ffmpeg.exe");
            File.WriteAllBytes(file, []);
            Assert.False(ReplayFFmpegInstaller.IsConfigured(folder.FullName));
            File.Copy(Environment.ProcessPath!, file, true);
            Assert.True(ReplayFFmpegInstaller.IsConfigured(folder.FullName));
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ReplayListRejectsCellEditingAndRowDeletion()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var model = new ReplayPageVM(null!, null!, null!, null!);
                var replay = new ReplayModel { Date = DateTime.UtcNow, Finish_time = 123f };
                model.Replays.Add(replay);
                var page = new ReplayPage(model);
                var grid = Assert.Single(((Grid)page.Content).Children.OfType<DataGrid>());
                page.Measure(new Size(1400, 600));
                page.Arrange(new Rect(0, 0, 1400, 600));
                page.UpdateLayout();

                Assert.Same(replay, Assert.Single(grid.Items.Cast<ReplayModel>()));
                Assert.False(grid.CanUserDeleteRows);
                Assert.True(grid.CanUserSortColumns);
                foreach (var column in grid.Columns.OfType<DataGridTextColumn>())
                {
                    grid.CurrentCell = new DataGridCellInfo(replay, column);
                    Assert.True(column.IsReadOnly);
                    Assert.False(grid.BeginEdit());
                }
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
