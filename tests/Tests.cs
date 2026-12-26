using AirPodsTray;
using Xunit;

public class ProximityPacketTests
{
    // 前 11 個位元組是實際收到的封包，後 16 個（加密內容）以 0 取代。
    public static byte[] Packet(string head) => [.. Convert.FromHexString(head), .. new byte[16]];

    [Theory]
    [InlineData("071901242053AA96310004")] // 右耳發送
    [InlineData("071901242033AAA6310004")] // 左耳發送
    public void BothSendersDescribeTheSameState(string head)
    {
        var s = ProximityPacket.Parse(Packet(head))!;
        Assert.Equal(0x2024, s.Model);
        Assert.Equal(new Pod(100, Charging: false, InEar: true), s.Left);
        Assert.Equal(new Pod(100, Charging: true, InEar: false), s.Right);
        Assert.Equal(60, s.CaseBattery);
        Assert.False(s.CaseCharging);
        Assert.False(s.BothInCase);
        Assert.True(s.LidOpen);
    }

    [Fact]
    public void UnknownBatteryIsNull()
    {
        var s = ProximityPacket.Parse(Packet("07190124202BF58F010004"))!;
        Assert.Equal(50, s.Left.Battery);
        Assert.Null(s.Right.Battery);
        Assert.Null(s.CaseBattery);
    }

    [Theory]
    [InlineData("")]
    [InlineData("0719")]
    [InlineData("1005011842")]
    public void RejectsOtherData(string hex) => Assert.Null(ProximityPacket.Parse(Convert.FromHexString(hex)));

    [Fact]
    public void RejectsPairingMode() => Assert.Null(ProximityPacket.Parse(Packet("071900242053AA96310004")));
}

public class PodsTrackerTests
{
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly PodsTracker _tracker = new() { Models = { 0x2024 } };
    private readonly List<(int, int)> _ear = [];
    private int _lid;

    public PodsTrackerTests()
    {
        _tracker.InEarChanged += (a, b) => _ear.Add((a, b));
        _tracker.LidOpened += () => _lid++;
    }

    private static PodsState S(int? left = 80, int? right = 80, bool l = true, bool r = true, int? box = null,
        bool inCase = false, bool lid = false, ushort model = 0x2024) =>
        new(model, new Pod(left, false, l), new Pod(right, false, r), box, false, inCase, lid);

    private void Feed(PodsState s, double seconds, int rssi = -50) => _tracker.Feed(s, rssi, T0.AddSeconds(seconds));

    [Fact]
    public void IgnoresOtherModelsAndWeakSignals()
    {
        Feed(S(model: 0x201B), 0);
        Feed(S(), 0, rssi: -84);
        Feed(S(), 0, rssi: -127);
        Assert.Null(_tracker.State);
    }

    [Fact]
    public void IgnoresNearbySetWithDifferentBattery()
    {
        Feed(S(), 0, -55);
        Feed(S(left: 30, right: 40), 1, -60);
        Assert.Equal(80, _tracker.State!.Left.Battery);
    }

    [Fact]
    public void StrongerSignalReplacesWrongSet()
    {
        Feed(S(left: 30, right: 40), 0, -75);
        Feed(S(), 1, -50);
        Assert.Equal(80, _tracker.State!.Left.Battery);
    }

    [Theory]
    [InlineData(0x2014, 80)] // 不同型號，電量相同
    [InlineData(0x2024, 20)] // 同型號，電量跳很多且新訊號明顯較強
    public void SwitchingSetsStartsWithFreshBatteryAndEarState(ushort model, int left)
    {
        _tracker.Models.Add(model);
        Feed(S(box: 70), 0, -65); Feed(S(box: 70), 1, -65);
        var next = S(left: left, right: null, l: false, r: false, model: model);
        Feed(next, 2, -40);
        Assert.Equal(next, _tracker.State);
        Assert.Equal(0, _tracker.WornCount);
        Feed(next, 3, -40);
        Assert.Empty(_ear);
    }

    [Fact]
    public void WeakerPairedModelCannotOverwriteTheCurrentSet()
    {
        _tracker.Models.Add(0x2014);
        Feed(S(), 0, -45);
        Feed(S(model: 0x2014, box: 40), 1, -55);
        Assert.Equal(S(), _tracker.State);
    }

    [Fact]
    public void LosingPairingClearsStateWithoutTriggeringPause()
    {
        Feed(S(), 0); Feed(S(), 1);
        _tracker.Models.Clear();
        _tracker.Tick(T0.AddSeconds(2));
        Assert.Null(_tracker.State);
        Assert.Equal(0, _tracker.WornCount);
        Assert.Empty(_ear);
    }

    [Fact]
    public void KeepsLastCaseBattery()
    {
        Feed(S(box: 60) with { CaseCharging = true }, 0);
        Feed(S(box: null) with { CaseCharging = true }, 1);
        Assert.Equal(60, _tracker.State!.CaseBattery);
        Assert.Equal(T0, _tracker.State.CachedCaseAt);
        Assert.False(_tracker.State.CaseCharging);
        Feed(S(box: 50) with { CaseCharging = true }, 2);
        Assert.Null(_tracker.State!.CachedCaseAt);
        Assert.True(_tracker.State.CaseCharging);
        Assert.Equal(50, _tracker.State.CaseBattery);
    }

    [Fact]
    public void MissingCaseExpiresEvenIfBothEarsKeepSending()
    {
        Feed(S(box: 0), 0);
        for (int i = 10; i < 1800; i += 10) Feed(S(), i);
        Assert.Equal(0, _tracker.State!.CaseBattery);
        Assert.Equal(T0, _tracker.State.CachedCaseAt);
        _tracker.Tick(T0.AddMinutes(30));
        Assert.Equal(S(), _tracker.State);
        Feed(S(box: 80), 1801);
        Assert.Equal(S(box: 80), _tracker.State);
    }

    [Fact]
    public void RepeatedReadingsRefreshTimeWithoutRedrawing()
    {
        var changes = 0;
        _tracker.Changed += () => changes++;
        Feed(S(box: 50), 0);
        Feed(S(box: 50), 25);
        Feed(S(), 40);
        Feed(S(), 45);
        Assert.Equal(T0.AddSeconds(25), _tracker.State!.CachedCaseAt);
        Assert.Equal(2, changes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingEarKeepsItsReadingButDoesNotDriveTheIcon(bool left)
    {
        var first = left ? S(left: 10) : S(right: 10);
        var partial = left ? S(left: null) : S(right: null);
        Feed(first, 0);
        Feed(partial, 10);
        Feed(partial, 29);
        Assert.Equal(80, TrayApp.IconBattery(_tracker.State));
        _tracker.Tick(T0.AddSeconds(30));
        var cached = left ? _tracker.State!.Left : _tracker.State!.Right;
        Assert.Equal(10, cached.Battery);
        Assert.Equal(T0, cached.CachedAt);
        Assert.Null(cached.LiveBattery);
        Assert.Equal(80, TrayApp.IconBattery(_tracker.State));
        // 電量跳動超過 10% 也要接受剛回報的耳機。
        Feed(S(), 31);
        Assert.Equal(S(), _tracker.State);
        Assert.Empty(_ear);
    }

    [Fact]
    public void EarAndCaseExpireAtTheirOwnLastReportPlusThirtyMinutes()
    {
        Feed(S(right: 0, box: 60), 0);
        Feed(S(right: 0), 10);
        var missing = S(right: null, r: false);
        Feed(missing, 20);
        var changes = 0;
        _tracker.Changed += () => changes++;
        for (int i = 30; i < 1800; i += 10) Feed(missing, i);
        Assert.Equal(0, changes);
        Assert.Equal(T0.AddSeconds(10), _tracker.State!.Right.CachedAt);
        Assert.Equal(T0, _tracker.State.CachedCaseAt);
        Assert.Equal(0, _tracker.State.Right.Battery);
        Assert.Equal("左耳使用中", FlyoutForm.Status(_tracker.State));
        Feed(missing, 1800);
        Assert.Null(_tracker.State!.CaseBattery);
        Assert.Null(_tracker.State.CachedCaseAt);
        Assert.Equal(0, _tracker.State.Right.Battery);
        _tracker.Tick(T0.AddSeconds(1810));
        Assert.Equal(missing, _tracker.State);
        Assert.Equal(2, changes);
        Feed(S(right: 90), 1811);
        Assert.Equal(S(right: 90), _tracker.State);
    }

    [Fact]
    public void HistoricalChargeDoesNotMaskTheLatestWearingFlags()
    {
        Feed(S() with { Right = new(20, true, false) }, 0);
        Feed(S() with { Right = new(null, true, false) }, 3);
        Assert.False(_tracker.State!.Right.Charging);
        Assert.Equal(T0, _tracker.State.Right.CachedAt);
        Feed(S(right: null), 6);
        Assert.True(_tracker.State!.Right.InEar);
        Assert.Equal(T0, _tracker.State.Right.CachedAt);
        Feed(S(right: 20), 8);
        Assert.Null(_tracker.State!.Right.CachedAt);
        Assert.Equal("低電量", FlyoutForm.Status(_tracker.State));
    }

    [Fact]
    public void NewSetAndNeverSeenSideDoNotInheritHistory()
    {
        _tracker.Models.Add(0x2014);
        Feed(S(left: null), 0);
        Assert.Null(_tracker.State!.Left.CachedAt);
        Feed(S(left: 80, right: 90, box: 40), 1, -65);
        Feed(S(left: null, right: null), 2, -65);
        Assert.Null(TrayApp.IconBattery(_tracker.State));
        var next = S(left: null, right: null, model: 0x2014);
        Feed(next, 3, -40);
        Assert.Equal(next, _tracker.State);
    }

    [Fact]
    public void LosingTheSignalDropsAllCachedValues()
    {
        Feed(S(box: 90), 0);
        Feed(S(right: null), 5);
        Feed(S(right: null), 35);
        Assert.Equal(S(right: null), _tracker.State);
    }

    [Fact]
    public void EarChangeNeedsTwoPackets()
    {
        Feed(S(), 0); Feed(S(), 1);
        Feed(S(l: false), 2); Feed(S(), 3); Feed(S(), 4); // 單一雜訊
        Assert.Empty(_ear);
        Feed(S(l: false), 5); Feed(S(l: false), 6);
        Assert.Equal([(2, 1)], _ear);
    }

    [Fact]
    public void GoesOfflineAndForgetsEarState()
    {
        Feed(S(), 0); Feed(S(), 1);
        _tracker.Tick(T0.AddSeconds(20));
        Assert.NotNull(_tracker.State);
        _tracker.Tick(T0.AddSeconds(40));
        Assert.Null(_tracker.State);
        Feed(S(l: false, r: false), 41); Feed(S(l: false, r: false), 42);
        Assert.Empty(_ear);
    }

    [Fact]
    public void WornCountIsConfirmedAndClearsWhenOffline()
    {
        Feed(S(r: false), 0);
        Assert.Equal(0, _tracker.WornCount); // 一個封包還不算
        Feed(S(r: false), 1);
        Assert.Equal(1, _tracker.WornCount);
        _tracker.Tick(T0.AddSeconds(40));
        Assert.Equal(0, _tracker.WornCount);
    }

    [Fact]
    public void LidOpenFiresOncePerOpening()
    {
        var open = S(l: false, r: false, inCase: true, lid: true);
        Feed(open, 0); Feed(open, 1);
        Assert.Equal(1, _lid);
        Feed(open with { LidOpen = false }, 2);
        Feed(open, 3);
        Assert.Equal(2, _lid);
    }

    [Fact]
    public void PuttingPodsBackIntoOpenCaseIsNotAnOpening()
    {
        Feed(S(lid: true), 0);
        Feed(S(l: false, r: false, inCase: true, lid: true), 1);
        Assert.Equal(0, _lid);
    }
}

public class PairedAirPodsTests
{
    private readonly Dictionary<ushort, HashSet<string>> _devices = new()
    {
        [0x2002] = ["AirPods", "A"],
        [0x2024] = ["AirPods Pro", "小白 (USB-C)"],
    };

    [Theory]
    [InlineData("AirPods Pro")]
    [InlineData("耳機 (AirPods Pro)")]
    [InlineData("耳機 (小白 (USB-C))")]
    [InlineData("Headphones (2- airpods pro Stereo)")]
    [InlineData("Headset (AirPods Pro Hands-Free AG Audio)")]
    public void OnlyMatchesTheFullNameOfTheTrackedModel(string output)
    {
        Assert.True(PairedAirPods.MatchesOutput(_devices, 0x2024, output));
        Assert.False(PairedAirPods.MatchesOutput(_devices, 0x2002, output));
    }

    [Fact]
    public void AmbiguousOrUnrelatedOutputsCannotControlMusic()
    {
        Assert.True(PairedAirPods.MatchesOutput(_devices, 0x2002, "耳機 (AirPods)"));
        Assert.False(PairedAirPods.MatchesOutput(_devices, 0x2002, "Speakers (USB Audio)"));
        _devices[0x2024].Add("AirPods");
        Assert.False(PairedAirPods.MatchesOutput(_devices, 0x2002, "耳機 (AirPods)"));
        Assert.False(PairedAirPods.MatchesOutput(_devices, 0x2024, "耳機 (AirPods)"));
        _devices.Clear();
        Assert.False(PairedAirPods.MatchesOutput(_devices, 0x2002, "AirPods"));
    }
}

public class EarPlaybackTests
{
    private sealed class FakeMedia : IMediaControl, IMediaSession
    {
        public bool Playing = true;
        public int Pauses, Resumes;
        public string? Output = "AirPods A";
        public FakeMedia? OtherSession;
        public TaskCompletionSource<bool>? PauseResult;
        public Action? OnResume;

        public Task<string?> AirPodsOutputAsync() => Task.FromResult(Output);
        public bool IsCurrentAirPodsOutput(string id) => Output == id;
        public Task<IReadOnlyList<IMediaSession>> SessionsAsync() =>
            Task.FromResult<IReadOnlyList<IMediaSession>>(OtherSession == null ? [this] : [this, OtherSession]);
        public Task<bool> PauseIfPlayingAsync()
        {
            if (!Playing) return Task.FromResult(false);
            Pauses++;
            Playing = false;
            return PauseResult?.Task ?? Task.FromResult(true);
        }
        public Task ResumeIfPausedAsync()
        {
            Resumes++;
            Playing = true;
            OnResume?.Invoke();
            return Task.CompletedTask;
        }
    }

    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly FakeMedia _media = new();
    private readonly EarPlayback _playback;
    public EarPlaybackTests() => _playback = new EarPlayback(_media);
    private Task Ear(int before, int after, double minutes = 0) => _playback.OnInEarChangedAsync(before, after, T0.AddMinutes(minutes));

    [Fact]
    public async Task PausesAndResumes()
    {
        await Ear(2, 1); await Ear(1, 2);
        Assert.Equal((1, 1), (_media.Pauses, _media.Resumes));
    }

    [Fact]
    public async Task SingleEarListeningWorks()
    {
        await Ear(1, 0); await Ear(0, 1);
        Assert.Equal((1, 1), (_media.Pauses, _media.Resumes));
    }

    [Fact]
    public async Task ResumesOnlyWhenBothAreBack()
    {
        await Ear(2, 1); await Ear(1, 0); await Ear(0, 1);
        Assert.Equal(0, _media.Resumes);
        await Ear(1, 2);
        Assert.Equal(1, _media.Resumes);
    }

    [Fact]
    public async Task NeverStartsMusicItDidNotPause()
    {
        _media.Playing = false;
        await Ear(2, 0); await Ear(0, 2);
        Assert.Equal(0, _media.Resumes);
    }

    [Fact]
    public async Task DoesNotResumeAfterALongBreak()
    {
        await Ear(2, 0); await Ear(0, 2, minutes: 30);
        Assert.Equal(0, _media.Resumes);
    }

    [Theory]
    [InlineData(null)] // 切到喇叭
    [InlineData("AirPods B")]
    public async Task OutputChangeDiscardsResume(string? other)
    {
        await Ear(2, 0);
        _media.Output = other;
        await Ear(0, 2);
        _media.Output = "AirPods A";
        await Ear(2, 0); await Ear(0, 2);
        Assert.Equal(0, _media.Resumes);
    }

    [Fact]
    public async Task ResumesOnlyTheSessionThatWasPaused()
    {
        var other = new FakeMedia { Playing = false };
        _media.OtherSession = other;
        await Ear(2, 0);
        _media.OtherSession = new FakeMedia { Playing = false };
        await Ear(0, 2);
        Assert.Equal(1, _media.Resumes);
        Assert.Equal(0, other.Resumes);
        Assert.Equal(0, _media.OtherSession.Resumes);
    }

    [Fact]
    public async Task RechecksOutputBeforeEachSession()
    {
        _media.OtherSession = new FakeMedia();
        _media.OnResume = () => _media.Output = null;
        await Ear(2, 0); await Ear(0, 2);
        Assert.Equal(1, _media.Resumes);
        Assert.Equal(0, _media.OtherSession.Resumes);
    }

    [Fact]
    public async Task ResetCancelsPendingResume()
    {
        await Ear(2, 0);
        _playback.Reset();
        await Ear(0, 2);
        Assert.Equal(0, _media.Resumes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReacquiringEarbudsDoesNotResumeOldPlayback(bool firstGoesOffline)
    {
        var tracker = new PodsTracker { Models = { 0x2024, 0x2014 } };
        var changes = new List<Task>();
        tracker.Changed += () => { if (tracker.State == null) _playback.Reset(); };
        tracker.InEarChanged += (before, after) => changes.Add(Ear(before, after));

        async Task FeedTwice(ushort model, bool worn, int second, int signal)
        {
            var pod = new Pod(80, false, worn);
            var packet = new PodsState(model, pod, pod, null, false, false, false);
            tracker.Feed(packet, signal, T0.AddSeconds(second));
            tracker.Feed(packet, signal, T0.AddSeconds(second + 1));
            await Task.WhenAll(changes);
        }

        await FeedTwice(0x2024, true, 0, -60);
        await FeedTwice(0x2024, false, 2, -60);
        Assert.Equal(1, _media.Pauses);
        if (firstGoesOffline) tracker.Tick(T0.AddSeconds(35));
        ushort next = firstGoesOffline ? (ushort)0x2024 : (ushort)0x2014;
        int start = firstGoesOffline ? 40 : 5;
        await FeedTwice(next, false, start, -40);
        await FeedTwice(next, true, start + 2, -40);
        Assert.Equal(2, tracker.WornCount);
        Assert.Equal(0, _media.Resumes);
    }

    [Fact]
    public async Task SameModelHandoverCannotResumePlaybackPausedByTheOtherSource()
    {
        var tracker = new PodsTracker { Models = { 0x2024 } };
        var changes = new List<Task>();
        tracker.Changed += () => { if (tracker.State == null) _playback.Reset(); };
        tracker.InEarChanged += (before, after) => changes.Add(Ear(before, after));
        void Send(ulong source, int second, bool worn)
        {
            var pod = new Pod(80, false, worn);
            tracker.Feed(new(0x2024, pod, pod, null, false, false, false), -45, T0.AddSeconds(second), source);
        }

        Send(1, 0, true); Send(1, 1, true);
        Send(1, 2, false); Send(1, 3, false);
        await Task.WhenAll(changes);
        Assert.Equal(1, _media.Pauses);
        Send(2, 4, true); Send(2, 5, true);
        Send(2, 8, false); Send(2, 9, false);
        Send(2, 10, true); Send(2, 11, true);
        await Task.WhenAll(changes);
        Assert.Equal(2, tracker.WornCount);
        Assert.Equal(0, _media.Resumes);
    }

    [Fact]
    public async Task ResetDuringResumeSkipsRemainingSessions()
    {
        _media.OtherSession = new FakeMedia();
        _media.OnResume = _playback.Reset;
        await Ear(2, 0); await Ear(0, 2);
        Assert.Equal(1, _media.Resumes);
        Assert.Equal(0, _media.OtherSession.Resumes);
    }

    [Fact]
    public async Task ResetInvalidatesInFlightPauseAndQueuedWork()
    {
        _media.PauseResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pausing = Ear(2, 1);
        Assert.Equal(1, _media.Pauses);
        var queued = Ear(1, 0);
        _playback.Reset();
        _media.Playing = true;
        _media.PauseResult.SetResult(true);
        await Task.WhenAll(pausing, queued);
        Assert.Equal(1, _media.Pauses);
        await Ear(0, 2);
        Assert.Equal(0, _media.Resumes);
    }
}

public class IconBatteryTests
{
    private static PodsState S(Pod l, Pod r) => new(0x2024, l, r, 60, false, false, false);

    [Fact]
    public void OnlyHistoricalLevelsLeaveTheIconBlank()
    {
        var old = new Pod(10, false, false) { CachedAt = DateTime.UtcNow };
        Assert.Null(TrayApp.IconBattery(S(old, old)));
        Assert.Equal(90, TrayApp.IconBattery(S(old, new(90, true, false))));
        Assert.False(TrayApp.IsLow(old));
    }

    [Fact]
    public void IntermittentReportsNeitherTriggerNorRepeatLowAlerts()
    {
        var low = new Pod(10, false, false);
        var old = low with { CachedAt = DateTime.UtcNow };
        bool alerted = false;
        Assert.False(TrayApp.UpdateLowAlert(old, ref alerted));
        Assert.True(TrayApp.UpdateLowAlert(low, ref alerted));
        Assert.False(TrayApp.UpdateLowAlert(old, ref alerted));
        Assert.False(TrayApp.UpdateLowAlert(low, ref alerted));
        Assert.False(TrayApp.UpdateLowAlert(low with { Battery = 60 }, ref alerted));
        Assert.True(TrayApp.UpdateLowAlert(low, ref alerted));
    }

    [Fact]
    public void PicksTheLowestPodThatIsNotCharging()
    {
        Assert.Null(TrayApp.IconBattery(null));
        Assert.Equal(70, TrayApp.IconBattery(S(new(70, false, true), new(20, true, false))));
        Assert.Equal(20, TrayApp.IconBattery(S(new(70, true, false), new(20, true, false))));
        Assert.Equal(40, TrayApp.IconBattery(S(new(70, false, true), new(40, false, true))));
        Assert.Equal(70, TrayApp.IconBattery(S(new(70, false, true), new(null, false, false))));
    }
}

public class RetryBackoffTests
{
    [Fact]
    public void SlowsDownInsteadOfRetryingForever()
    {
        // 舊程式在藍牙不可用時每 3 秒重試，17 小時約兩萬次。
        var start = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var backoff = new RetryBackoff();
        var tries = 0;
        for (var t = start; t < start.AddHours(17); t = t.AddSeconds(5))
            if (backoff.Ready(t)) { tries++; backoff.Failed(t); }
        Assert.InRange(tries, 1000, 1030);

        backoff.Reset();
        Assert.True(backoff.Ready(start));
    }
}

public class AdvertisementScannerTests
{
    private sealed class FakeSource : IAdvertisementSource
    {
        public bool BluetoothOff;
        public int Starts, Stops;
        private ScanStatus _status = ScanStatus.Created;
        public bool StatusThrows;
        public ScanStatus Status
        {
            get => StatusThrows ? throw new InvalidOperationException("裝置已移除") : _status;
            set => _status = value;
        }
        public void Start()
        {
            Starts++;
            if (BluetoothOff) throw new InvalidOperationException("裝置尚未就緒。");
            Status = ScanStatus.Running;
        }
        public void Stop() => Stops++;
    }

    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly List<FakeSource> _created = [];
    private readonly AdvertisementScanner _scanner;
    private bool _off;

    public AdvertisementScannerTests() => _scanner = new AdvertisementScanner(() =>
    {
        _created.Add(new FakeSource { BluetoothOff = _off });
        return _created[^1];
    });

    // 和正式程式一樣，每 5 秒檢查一次。
    private void Run(int from, int to) { for (var t = from; t <= to; t += 5) _scanner.EnsureRunning(T0.AddSeconds(t)); }

    [Fact]
    public void StartsOnceAndStaysRunning()
    {
        Run(0, 600);
        Assert.Equal(1, Assert.Single(_created).Starts);
        Assert.False(_scanner.Unavailable);
    }

    [Fact]
    public void BluetoothOffThenOnRecoversWithinAMinute()
    {
        _off = true;
        Run(0, 3600);
        Assert.True(_scanner.Unavailable);
        var source = Assert.Single(_created);     // 重試時不會一直建立新物件
        Assert.InRange(source.Starts, 50, 70);    // 一小時約 60 次

        source.BluetoothOff = false;
        Run(3605, 3670);
        Assert.False(_scanner.Unavailable);
    }

    [Fact]
    public void AbortedScanIsRebuilt()
    {
        Run(0, 10);
        _created[0].Status = ScanStatus.Stopped;  // 執行中把藍牙關掉
        _off = true;
        Run(15, 20);
        Assert.True(_scanner.Unavailable);
        Assert.Equal(1, _created[0].Stops);
        Assert.Equal(2, _created.Count);
    }

    [Fact]
    public void RestartDoesNotWaitForTheDelay()
    {
        _off = true;
        Run(0, 600);
        _off = false;
        _scanner.Restart(T0.AddSeconds(601));
        Assert.False(_scanner.Unavailable);
        Run(605, 605);
        Assert.False(_scanner.Unavailable);
    }

    [Fact]
    public void ScanThatDiesImmediatelyDoesNotSpin()
    {
        for (var t = 0; t < 3600; t += 5)
        {
            _scanner.EnsureRunning(T0.AddSeconds(t));
            _created[^1].Status = ScanStatus.Stopped;
        }
        Assert.InRange(_created.Count, 50, 70);
    }

    [Fact]
    public void CreationFailuresBackOffThenRecover()
    {
        var attempts = 0;
        using var scanner = new AdvertisementScanner(() =>
            ++attempts <= 2 ? throw new InvalidOperationException("建立失敗") : new FakeSource());
        for (var i = 0; i < 15; i++) scanner.EnsureRunning(T0.AddSeconds(i));
        Assert.True(scanner.Unavailable);
        Assert.Equal(2, attempts);
        scanner.EnsureRunning(T0.AddSeconds(15));
        Assert.False(scanner.Unavailable);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public void BrokenStatusReleasesSourceAndBacksOff()
    {
        Run(0, 5);
        var broken = Assert.Single(_created);
        broken.StatusThrows = true;
        _scanner.EnsureRunning(T0.AddSeconds(10));
        Assert.True(_scanner.Unavailable);
        Assert.Equal(1, broken.Stops);
        _scanner.EnsureRunning(T0.AddSeconds(11));
        Assert.Single(_created);
        _scanner.EnsureRunning(T0.AddSeconds(15));
        Assert.False(_scanner.Unavailable);
        Assert.Equal(2, _created.Count);
    }

    [Fact]
    public void BrokenStatusAfterStartDoesNotCreateAHotLoop()
    {
        var source = new FakeSource { StatusThrows = true };
        using var scanner = new AdvertisementScanner(() => source);
        for (var i = 0; i < 3600; i++) scanner.EnsureRunning(T0.AddSeconds(i));
        Assert.True(scanner.Unavailable);
        Assert.InRange(source.Starts, 50, 70);
        Assert.Equal(source.Starts, source.Stops);
    }
}

public class AutoStartTests
{
    private const string Exe = "\"C:\\Apps\\AirPodsTray.exe\"";

    [Fact]
    public void ActiveOnlyWhenPointingHereAndNotDisabled()
    {
        Assert.False(AutoStart.IsActive(null, Exe, null));
        Assert.True(AutoStart.IsActive(Exe, Exe, null));
        Assert.True(AutoStart.IsActive(Exe.ToUpperInvariant(), Exe, [2, 0, 0]));
        Assert.False(AutoStart.IsActive(Exe, Exe, [3, 0, 0])); // 在工作管理員停用
        Assert.False(AutoStart.IsActive("\"D:\\Old\\AirPodsTray.exe\"", Exe, null));
    }

    [Fact]
    public void BrokenWhenTheFileIsGone()
    {
        Assert.False(AutoStart.IsBroken(Exe, path => path == @"C:\Apps\AirPodsTray.exe"));
        Assert.True(AutoStart.IsBroken(Exe, _ => false));
    }
}

public class AppSettingsTests
{
    [Fact]
    public void InterruptedSaveKeepsPreviousSettingsAndCleansUp()
    {
        var dir = Directory.CreateTempSubdirectory("AirPodsTray-");
        var path = Path.Combine(dir.FullName, "settings.ini");
        try
        {
            var settings = new AppSettings { AutoPause = false };
            settings.SaveTo(path);
            settings.AutoPause = true;
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                var error = Record.Exception(() => settings.SaveTo(path));
                Assert.True(error is IOException or UnauthorizedAccessException);
                Assert.False(AppSettings.Parse(File.ReadAllLines(path)).AutoPause);
                Assert.Single(dir.GetFiles());
            }
            settings.SaveTo(path);
            Assert.True(AppSettings.Parse(File.ReadAllLines(path)).AutoPause);
            Assert.Single(dir.GetFiles());
        }
        finally
        {
            File.Delete(path);
            dir.Delete();
        }
    }

    [Fact]
    public void RoundTrips()
    {
        var s = AppSettings.Parse(new AppSettings { AutoPause = false, KeepAwake = true }.Format());
        Assert.False(s.AutoPause);
        Assert.True(s.KeepAwake);
        Assert.True(s.PopupOnLidOpen);
        Assert.True(s.LowBatteryAlert);
    }

    [Fact]
    public void DamagedFileFallsBackToDefaults()
    {
        var s = AppSettings.Parse(["", "???", "AutoPause=maybe", "Unknown=true", "KeepAwake = TRUE "]);
        Assert.True(s.AutoPause);
        Assert.True(s.KeepAwake);
    }
}

public class SingleInstanceTests
{
    [Fact]
    public void SecondInstanceNotifiesTheFirstEveryTime()
    {
        var name = "AirPodsTray.Test." + Guid.NewGuid();
        using var first = new SingleInstance(name);
        using var notified = new SemaphoreSlim(0);
        first.OnNotified(() => notified.Release());
        Assert.True(first.IsFirst);

        for (var i = 0; i < 3; i++)
        {
            using var second = new SingleInstance(name);
            Assert.False(second.IsFirst);
            second.NotifyFirst();
            Assert.True(notified.Wait(TimeSpan.FromSeconds(5)));
        }
        Assert.Equal(0, notified.CurrentCount);
    }
}
