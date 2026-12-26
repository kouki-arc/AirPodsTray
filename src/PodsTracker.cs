namespace AirPodsTray;

/// <summary>把零散的廣播整理成穩定的狀態。不碰系統 API，時間由外部傳入。</summary>
public sealed class PodsTracker
{
    public const int MinRssi = -80;
    public static readonly TimeSpan OfflineAfter = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan BatteryRetention = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan SourceQuietPeriod = TimeSpan.FromSeconds(5);

    private DateTime _lastSeen;
    // 廣播位址可能輪替。只用於區分近期封包，不存檔、不視為配對身分。
    private ulong _source;
    private (ulong Source, DateTime At)? _candidate;
    private DateTime _leftAt, _rightAt, _caseAt;
    private int _lastRssi;
    private (bool Left, bool Right)? _confirmedEar;
    private (bool Left, bool Right)? _pendingEar;

    /// <summary>已和這台電腦配對的型號；其他型號一律忽略。</summary>
    public HashSet<ushort> Models { get; } = [];
    public PodsState? State { get; private set; }
    /// <summary>已確認（排除雜訊）戴著幾邊；沒有訊號時為 0。</summary>
    public int WornCount => _confirmedEar is { } ear ? Count(ear) : 0;

    public event Action? Changed;
    public event Action? LidOpened;
    /// <summary>戴著的耳機數量改變（原本, 現在）。</summary>
    public event Action<int, int>? InEarChanged;

    public void Feed(PodsState packet, int rssi, DateTime now, ulong source = 0)
    {
        if (rssi < MinRssi || rssi == -127 || !Models.Contains(packet.Model)) return;
        Tick(now);

        var previous = State;
        var continuingOpenLid = false;
        if (previous?.Model == packet.Model && source != _source)
        {
            // 同型號交錯廣播時不切換。舊來源安靜一段時間且新來源連續出現才交接。
            var confirmed = _candidate is { } next && next.Source == source &&
                now - next.At <= SourceQuietPeriod && now - _lastSeen >= SourceQuietPeriod;
            _candidate = (source, now);
            if (!confirmed) return;
            // 來源輪替本身不算新一次開蓋。
            continuingOpenLid = previous.LidOpen;
            Reset();
            previous = null;
        }
        else if (previous != null && LooksLikeAnotherSet(previous, packet))
        {
            // 同時收到多副時維持目前這副，直到另一副明顯較近或原本的已離線。
            if (rssi <= _lastRssi + 10) return;
            Reset();
            previous = null;
        }

        _source = source;
        _candidate = null;
        _lastSeen = now;
        _lastRssi = rssi;

        // 只有收到該部件的實際讀值才延長期限。未知電量不能讓舊數字一直存活。
        if (packet.Left.Battery.HasValue) _leftAt = now;
        if (packet.Right.Battery.HasValue) _rightAt = now;
        if (packet.CaseBattery.HasValue) _caseAt = now;
        State = packet with
        {
            Left = KeepLevel(packet.Left, previous?.Left, _leftAt),
            Right = KeepLevel(packet.Right, previous?.Right, _rightAt),
            CaseBattery = packet.CaseBattery ?? previous?.CaseBattery,
            CachedCaseAt = packet.CaseBattery == null && previous?.CaseBattery != null ? _caseAt : null,
            CaseCharging = packet.CaseBattery.HasValue && packet.CaseCharging,
        };

        if (State != previous) Changed?.Invoke();
        if (packet.LidOpen && packet.BothInCase && !continuingOpenLid && previous is not { LidOpen: true })
            LidOpened?.Invoke();
        UpdateEar((packet.Left.InEar, packet.Right.InEar));
    }

    private static Pod KeepLevel(Pod current, Pod? previous, DateTime lastReport)
    {
        if (current.Battery.HasValue || previous?.Battery == null) return current;
        // 沿用電量和時間，不沿用舊的配戴或充電狀態。
        return current with { Battery = previous.Battery, CachedAt = lastReport, Charging = false };
    }

    public void Tick(DateTime now)
    {
        if (State is not { } s) return;
        if (!Models.Contains(s.Model) || now - _lastSeen >= OfflineAfter)
        {
            Reset();
            return;
        }

        // 三個部件的時間分開計算。其他部件仍在廣播時，舊讀值最多保留半小時。
        if (s.Left.CachedAt is { } left && now - left >= BatteryRetention)
            s = s with { Left = s.Left with { Battery = null, CachedAt = null } };
        if (s.Right.CachedAt is { } right && now - right >= BatteryRetention)
            s = s with { Right = s.Right with { Battery = null, CachedAt = null } };
        if (s.CachedCaseAt is { } box && now - box >= BatteryRetention)
            s = s with { CaseBattery = null, CachedCaseAt = null, CaseCharging = false };
        if (s == State) return;
        State = s;
        Changed?.Invoke();
    }

    /// <summary>中斷追蹤不等於拿下耳機。通知外部清掉這一副的暫停紀錄。</summary>
    public void Reset()
    {
        if (State == null) return;
        State = null;
        _source = 0;
        _candidate = null;
        _leftAt = _rightAt = _caseAt = default;
        _confirmedEar = _pendingEar = null;
        Changed?.Invoke();
    }

    // 連續兩個封包一致才算數，避免單一雜訊封包讓音樂忽停忽放。
    private void UpdateEar((bool Left, bool Right) ear)
    {
        if (ear != _pendingEar) { _pendingEar = ear; return; }
        if (ear == _confirmedEar) return;

        var before = _confirmedEar;
        _confirmedEar = ear;
        if (before is not { } b) return;
        int from = Count(b), to = Count(ear);
        if (from != to) InEarChanged?.Invoke(from, to);
    }

    private static int Count((bool Left, bool Right) ear) => (ear.Left ? 1 : 0) + (ear.Right ? 1 : 0);

    // 同型號但電量突然跳很多，多半是旁邊別人的耳機。
    private static bool LooksLikeAnotherSet(PodsState a, PodsState b) =>
        a.Model != b.Model || Differs(a.Left.LiveBattery, b.Left.LiveBattery) || Differs(a.Right.LiveBattery, b.Right.LiveBattery);

    private static bool Differs(int? a, int? b) => a is { } x && b is { } y && Math.Abs(x - y) > 10;
}
