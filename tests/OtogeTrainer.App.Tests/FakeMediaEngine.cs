using System.IO;
using OtogeTrainer.Core.Playback;

namespace OtogeTrainer.App.Tests;

/// <summary>
/// 가짜 재생 엔진. 실제 엔진처럼 새 파일을 열면 앞선 열기가 시간 초과로 끝난다.
/// <see cref="HoldLoads"/> 를 켜면 <see cref="CompleteLoad"/> 를 부를 때까지 열기가 끝나지 않는다.
/// </summary>
internal sealed class FakeMediaEngine : IMediaEngine
{
    private TaskCompletionSource? _loading;

    public bool HoldLoads { get; set; }
    public List<string> Loaded { get; } = [];
    public List<string> SavedFrames { get; } = [];

    public bool IsReady => true;
    public Task WhenReady => Task.CompletedTask;

    public async Task LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        Loaded.Add(path);
        _loading?.TrySetException(new TimeoutException("앞선 열기가 취소됨"));
        var loading = _loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!HoldLoads) loading.SetResult();
        await loading.Task;
        FileLoaded?.Invoke(this, EventArgs.Empty);
    }

    public void CompleteLoad() => _loading!.TrySetResult();
    public void FailLoad() => _loading!.TrySetException(new InvalidOperationException("열 수 없는 파일"));

    public bool IsPaused { get; set; } = true;
    public TimeSpan Position { get; private set; }
    public TimeSpan? Duration => TimeSpan.FromMinutes(2);
    public double? FrameRate => 60;
    public long? FrameNumber => (long)(Position.TotalSeconds * 60);
    public double Speed { get; set; } = 1;
    public bool PitchCorrection { get; set; } = true;
    public int AudioDelayMs { get; set; }
    public int Volume { get; set; } = 100;
    public bool IsMuted { get; set; }

    public void SeekAbsolute(TimeSpan position) => Position = position;
    public void SeekRelative(TimeSpan delta) => Position += delta;
    public void StepFrame(int direction) => Position += TimeSpan.FromSeconds(direction / 60.0);

    public Task<bool> SaveFrameAsync(string path)
    {
        SavedFrames.Add(Path.GetFileName(path));
        return Task.FromResult(true);
    }

    public event EventHandler? FileLoaded;
    public void Dispose() { }
}
