namespace AirPodsTray;

internal interface ISilentStream : IDisposable
{
    bool Running { get; }
    void Start();
    void Stop();
}

/// <summary>由 UI 執行緒管理無聲串流。只有最後一次查詢可以啟動或關閉目前的輸出。</summary>
internal sealed class KeepAwake(IMediaControl media, ISilentStream stream) : IDisposable
{
    private string? _output;
    private int _generation;
    private bool _suspended, _disposed;
    public bool Running => stream.Running;

    public async Task UpdateAsync(bool enabled, bool worn)
    {
        if (_disposed || _suspended) return;
        if (!enabled || !worn)
        {
            Reset();
            return;
        }

        var check = ++_generation;
        try
        {
            // 在查詢新輸出前先釋放原本的串流，即使 Windows 回覆很慢也不繼續占用。
            if (_output != null && !media.IsCurrentAirPodsOutput(_output)) Stop();
            var output = await media.AirPodsOutputAsync();
            if (check != _generation) return;
            if (output == null || !media.IsCurrentAirPodsOutput(output))
            {
                Stop();
                return;
            }
            if (_output == output && stream.Running) return;
            Stop();
            stream.Start();
            if (!stream.Running) return;
            if (check != _generation || !media.IsCurrentAirPodsOutput(output)) Stop();
            else _output = output;
        }
        catch
        {
            if (check != _generation) return;
            Stop();
            throw;
        }
    }

    private void Stop()
    {
        _output = null;
        if (stream.Running) stream.Stop();
    }

    public void Reset()
    {
        _generation++;
        Stop();
    }

    public void SetSuspended(bool suspended)
    {
        _suspended = suspended;
        Reset();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Reset();
        stream.Dispose();
    }
}

