namespace AirPodsTray;

public enum ScanStatus { Created, Running, Stopped }

public interface IAdvertisementSource
{
    ScanStatus Status { get; }
    /// <summary>藍牙未開啟時會丟出例外。</summary>
    void Start();
    void Stop();
}

/// <summary>讓掃描保持執行：藍牙關閉、被移除或睡眠喚醒後，逐次拉長間隔重試。</summary>
public sealed class AdvertisementScanner(Func<IAdvertisementSource> create) : IDisposable
{
    private readonly RetryBackoff _backoff = new();
    private IAdvertisementSource? _source;

    /// <summary>藍牙關閉、被移除或拒絕掃描。</summary>
    public bool Unavailable { get; private set; }

    public void EnsureRunning(DateTime now)
    {
        try
        {
            var status = _source?.Status;
            if (status == ScanStatus.Running)
            {
                Unavailable = false;
                _backoff.Reset();
                return;
            }
            Unavailable = true;
            if (status == ScanStatus.Stopped) Release();
            if (!_backoff.Ready(now)) return;

            // 立即顯示啟動結果，但等下一輪仍在執行時才重設退避。
            _backoff.Failed(now);
            _source ??= create();
            try { _source.Start(); }
            catch (Exception) { return; } // 藍牙未開啟時沿用尚未啟動的物件
            Unavailable = _source.Status != ScanStatus.Running;
        }
        catch (Exception)
        {
            // 建立物件、讀取狀態時裝置也可能被拔除。丟棄失效物件再重建。
            Unavailable = true;
            Release();
            if (_backoff.Ready(now)) _backoff.Failed(now);
        }
    }

    /// <summary>不等重試間隔，立刻重新掃描。</summary>
    public void Restart(DateTime now)
    {
        Release();
        _backoff.Reset();
        EnsureRunning(now);
    }

    private void Release()
    {
        try { _source?.Stop(); } catch (Exception) { /* 藍牙已被移除 */ }
        _source = null;
    }

    public void Dispose() => Release();
}
