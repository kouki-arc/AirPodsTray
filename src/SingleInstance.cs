namespace AirPodsTray;

/// <summary>同時只允許執行一份；第二份啟動時通知第一份，然後自行結束。</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly EventWaitHandle _signal;
    private readonly Mutex _mutex;
    private RegisteredWaitHandle? _registration;

    public SingleInstance(string name)
    {
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}.Show");
        _mutex = new Mutex(true, $@"Local\{name}", out var first);
        IsFirst = first;
    }

    public bool IsFirst { get; }

    /// <summary>由第二份呼叫：請第一份現身。</summary>
    public void NotifyFirst() => _signal.Set();

    /// <summary>由第一份呼叫；callback 會在背景執行緒執行。</summary>
    public void OnNotified(Action callback) =>
        _registration = ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => callback(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _registration?.Unregister(null);
        _mutex.Dispose();
        _signal.Dispose();
    }
}
