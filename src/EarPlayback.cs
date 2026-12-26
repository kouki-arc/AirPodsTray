namespace AirPodsTray;

public interface IMediaControl
{
    Task<string?> AirPodsOutputAsync();
    bool IsCurrentAirPodsOutput(string id);
    Task<IReadOnlyList<IMediaSession>> SessionsAsync();
}

public interface IMediaSession
{
    Task<bool> PauseIfPlayingAsync();
    Task ResumeIfPausedAsync();
}

/// <summary>只恢復同一次配戴期間、同一輸出裝置上由自己暫停的工作階段。由 UI 執行緒呼叫。</summary>
public sealed class EarPlayback(IMediaControl media)
{
    public static readonly TimeSpan ResumeWindow = TimeSpan.FromMinutes(5);

    private sealed record Pending(int Count, DateTime At, string Output, List<IMediaSession> Sessions);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Pending? _pending;
    private int _generation;

    // 離線、換耳機或關閉設定時，已排隊及正在等待 Windows 回應的操作也要失效。
    public void Reset()
    {
        _generation++;
        _pending = null;
    }

    public void Tick(DateTime now)
    {
        if (_pending is { } p && (now < p.At || now - p.At > ResumeWindow)) _pending = null;
    }

    public async Task OnInEarChangedAsync(int before, int after, DateTime now)
    {
        var generation = _generation;
        await _gate.WaitAsync();
        try
        {
            if (generation != _generation) return;
            Tick(now);
            if (after < before)
            {
                var output = await media.AirPodsOutputAsync();
                if (generation != _generation) return;
                if (_pending?.Output != output) _pending = null;
                if (output == null) return;

                var paused = new List<IMediaSession>();
                foreach (var session in await media.SessionsAsync())
                {
                    if (generation != _generation || !media.IsCurrentAirPodsOutput(output)) return;
                    if (await session.PauseIfPlayingAsync()) paused.Add(session);
                }
                // 拿下第二邊時若沒有再暫停到東西，保留第一邊的續播條件。
                if (generation == _generation && paused.Count > 0)
                    _pending = new Pending(before, now, output, paused);
            }
            else if (_pending is { } p && after >= p.Count)
            {
                _pending = null;
                foreach (var session in p.Sessions)
                {
                    if (generation != _generation || !media.IsCurrentAirPodsOutput(p.Output)) return;
                    await session.ResumeIfPausedAsync();
                }
            }
        }
        finally { _gate.Release(); }
    }
}
