namespace AirPodsTray;

/// <summary>失敗後逐次拉長重試間隔（5 秒起，最多 60 秒）。</summary>
public sealed class RetryBackoff
{
    public static readonly TimeSpan First = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(60);

    private TimeSpan _delay = First;
    private DateTime _nextTry;

    public bool Ready(DateTime now) => now >= _nextTry;

    public void Failed(DateTime now)
    {
        _nextTry = now + _delay;
        _delay = _delay * 2 < Longest ? _delay * 2 : Longest;
    }

    public void Reset() => (_delay, _nextTry) = (First, default);
}
