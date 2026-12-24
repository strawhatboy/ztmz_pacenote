using System.Windows.Threading;
using ZTMZ.PacenoteTool.Base;
using ZTMZ.PacenoteTool.Codemasters;
using ZTMZ.PacenoteTool.Core;
using ZTMZ.PacenoteTool.WpfGUI.Models;
using ZTMZ.PacenoteTool.WpfGUI.ViewModels;
using ZTMZ.PacenoteTool.WpfGUI.Views;

namespace ZTMZ.PacenoteTool.Tests.WpfGUI;

[Collection("ReplayManager")]
public sealed class ReplayPlaybackTest
{
    [Fact]
    public void AudioExportRequiresAnAvailableRecording()
    {
        var row = new ReplayModel();
        Assert.False(row.CanExportAudio);
        row.HasVideo = true;
        Assert.True(row.CanExportAudio);
        row.Available = false;
        Assert.False(row.CanExportAudio);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(12, true)]
    public Task DataOnlyPlaybackUsesStageTimeWithoutVideoOrFfmpeg(int start, bool mixedTimestamps) =>
        RunOnDispatcher(async () =>
        {
            var folder = Directory.CreateTempSubdirectory();
            var manager = ReplayManager.Instance;
            var clock = new ManualClock();
            var game = new DirtRally2();
            var vm = new ReplayPlayingPageVM(new ReplayCatalogService(), clock) { ReplayGame = game };
            var page = new ReplayPlayingPage(vm);
            try
            {
                manager.Init(Path.Combine(folder.FullName, "replays.zdb"));
                var replay = new Replay
                {
                    track = "Stage", car = "Car", car_class = "Class", date = DateTime.UtcNow,
                    finish_time = start + 20, track_length = 200,
                    video_path = mixedTimestamps ? Path.Combine(folder.FullName, "missing.mp4") : ""
                };
                await manager.SaveReplayAsync(game, replay, [
                    new() { time = start, distance = 0 },
                    new() { time = start + 10, distance = 100, timestamp = mixedTimestamps ? TimeSpan.TicksPerMinute : 0 },
                    new() { time = start + 20, distance = 200, timestamp = mixedTimestamps ? 3 * TimeSpan.TicksPerMinute : 0 }
                ], []);
                vm.ReplayId = replay.id;
                await vm.OnNavigatedToAsync();
                Assert.Null(vm.VideoPath);
                Assert.False(vm.HasVideo);
                Assert.False(vm.IsPaused);
                Assert.Equal(20, vm.VideoLength);
                Assert.Equal(start, vm.LapTime);

                clock.Advance(2);
                vm.PlaySpeed = 2;
                clock.Advance(3);
                vm.UpdatePosition();
                Assert.Equal(8, vm.PlayPosition);
                Assert.Equal(80, vm.LapDistance);
                vm.SpaceKeyCommand.Execute(null);
                clock.Advance(60);
                vm.UpdatePosition();
                Assert.Equal(8, vm.PlayPosition);
                vm.GotoLapDistance = 100;
                Assert.Equal(10, vm.PlayPosition);
                Assert.Equal(start + 10, vm.LapTime);
                vm.RightKeyCommand.Execute(null);
                Assert.Equal(15, vm.PlayPosition);
                vm.BeginDrag();
                vm.SliderPosition = 4;
                vm.EndDrag(4);
                Assert.True(vm.IsPaused);
                Assert.Equal(40, vm.LapDistance);
                vm.SpaceKeyCommand.Execute(null);
                vm.BeginDrag();
                clock.Advance(35);
                vm.EndDrag(16);
                Assert.False(vm.IsPaused);
                clock.Advance(1);
                vm.UpdatePosition();
                Assert.Equal(18, vm.PlayPosition);
                clock.Advance(5);
                vm.UpdatePosition();
                Assert.True(vm.IsPaused);
                Assert.Equal(200, vm.LapDistance);
                vm.SpaceKeyCommand.Execute(null);
                Assert.False(vm.IsPaused);
                Assert.Equal(0, vm.PlayPosition);
                Assert.Equal(start, vm.LapTime);

                if (mixedTimestamps)
                {
                    // Simulate a file that exists but fails after WPF has opened the replay.
                    File.WriteAllText(replay.video_path, "unreadable");
                    await vm.OnNavigatedToAsync();
                    Assert.True(vm.HasVideo);
                    vm.VideoLength = 120;
                    vm.SpaceKeyCommand.Execute(null);
                    vm.SliderPosition = 60;
                    Assert.Equal(150, vm.LapDistance);
                    vm.MediaFailed();
                    Assert.True(vm.IsPaused);
                    Assert.False(vm.HasVideo);
                    Assert.Null(vm.VideoPath);
                    Assert.Equal(15, vm.PlayPosition);
                    Assert.Equal(150, vm.LapDistance);
                    Assert.Equal(20, vm.VideoLength);
                }

                var loading = vm.OnNavigatedToAsync();
                await vm.OnNavigatedFromAsync();
                await loading;
                Assert.True(vm.IsPaused);
                Assert.Equal(0, vm.VideoLength);
                Assert.Empty(vm.OverviewSpeedPoints);
                GC.KeepAlive(page);
            }
            finally
            {
                await vm.OnNavigatedFromAsync();
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                folder.Delete(true);
            }
        });

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(int seconds) => _ticks += seconds * TimestampFrequency;
    }

    private static Task RunOnDispatcher(Func<Task> test)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try { await test(); result.SetResult(); }
                catch (Exception error) { result.SetException(error); }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
