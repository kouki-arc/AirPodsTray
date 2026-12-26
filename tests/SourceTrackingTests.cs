using AirPodsTray;
using Xunit;

public class SourceTrackingTests
{
    private const ulong A = 11, B = 22;
    private static readonly DateTime Start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly PodsState Worn = new(0x2024, new(80, false, true), new(80, false, true), 70, false, false, false);
    private static readonly PodsState Box = new(0x2024, new(80, false, false), new(80, false, false), 20, false, true, true);
    private readonly PodsTracker _tracker = new() { Models = { 0x2024 } };
    private int _lids, _resets, _earChanges;

    public SourceTrackingTests()
    {
        _tracker.LidOpened += () => _lids++;
        _tracker.Changed += () => { if (_tracker.State == null) _resets++; };
        _tracker.InEarChanged += (_, _) => _earChanges++;
    }

    private void Send(PodsState s, double seconds, ulong from, int strength = -46)
        => _tracker.Feed(s, strength, Start.AddSeconds(seconds), from);

    [Theory]
    [InlineData(-67)]
    [InlineData(-46)]
    [InlineData(-22)]
    public void InterleavedSourcesWithIdenticalLevelsCannotChangeEachOthersState(int rssi)
    {
        Send(Worn, 0, A);
        Send(Worn, 1, A);
        for (var i = 2; i < 122; i += 4)
        {
            Send(Box, i, B, rssi);
            Send(Box, i + 1, B, rssi);
            Send(Worn with { CaseBattery = null }, i + 2, A);
            Send(Worn with { CaseBattery = null }, i + 3, A);
        }
        Assert.Equal(70, _tracker.State!.CaseBattery);
        Assert.Equal(Start.AddSeconds(1), _tracker.State.CachedCaseAt);
        Assert.Equal(2, _tracker.WornCount);
        Assert.Equal((0, 0, 0), (_lids, _earChanges, _resets));
    }

    [Fact]
    public void AddressRotationWhileCaseRemainsOpenDoesNotRepeatThePopup()
    {
        Send(Box, 0, A);
        Send(Box, 5, B);
        Send(Box, 6, B);
        Assert.Equal(1, _resets);
        Assert.Equal(1, _lids);
        Send(Box with { LidOpen = false }, 7, B);
        Send(Box, 8, B);
        Assert.Equal(2, _lids);
    }

    [Fact]
    public void NormalSingleSourceStillHandlesWearingAndOpeningTheCase()
    {
        Send(Worn, 0, A); Send(Worn, 1, A);
        var single = Worn with { Right = new(null, false, false) };
        Send(single, 2, A); Send(single, 3, A);
        Assert.Equal(1, _tracker.WornCount);
        Assert.Equal(Start.AddSeconds(1), _tracker.State!.Right.CachedAt);
        Send(Worn, 4, A); Send(Worn, 5, A);
        Assert.Equal(2, _earChanges);
        Send(Box, 6, A); Send(Box, 7, A);
        Assert.Equal(1, _lids);
        Assert.Equal(3, _earChanges);
    }

    [Fact]
    public void SingleOutlierDoesNotSwitchAndConfirmedHandoverStartsClean()
    {
        Send(Worn, 0, A); Send(Worn, 1, A);
        Send(Box, 9, B);
        Assert.Equal(Worn, _tracker.State);
        Send(Worn, 10, A);
        var next = Box with { CaseBattery = null, Left = new(null, false, false), LidOpen = false };
        Send(next, 14, B);
        Assert.Equal(Worn, _tracker.State);
        Send(next, 15, B);
        Assert.Equal(next, _tracker.State);
        Send(next, 16, B);
        Assert.Equal(0, _tracker.WornCount);
        Assert.Equal((0, 0, 1), (_lids, _earChanges, _resets));
        Send(next with { LidOpen = true }, 17, B);
        Assert.Equal(1, _lids);
    }

    [Fact]
    public void UnconfirmedOrWeakSourcesDoNotExtendTheOriginalTimeout()
    {
        Send(Worn, 0, A);
        Send(Box, 10, B); Send(Box, 12, B, -95);
        Send(Box, 25, B); Send(Box, 26, 33);
        _tracker.Tick(Start.AddSeconds(30));
        Assert.Null(_tracker.State);
        Send(Box, 31, B);
        Assert.Equal(Box, _tracker.State);
        Assert.Equal((1, 0, 1), (_lids, _earChanges, _resets));
    }

    [Fact]
    public void UnknownSourceCannotMixItsCacheWithAKnownOne()
    {
        Send(Worn, 0, 0);
        var next = Worn with { CaseBattery = null };
        Send(next, 7, A); Send(next, 8, A);
        Assert.Equal(next, _tracker.State);
        Send(Box, 9, 0); Send(Box, 10, 0);
        Assert.Equal(next, _tracker.State);
        Assert.Equal((0, 0, 1), (_lids, _earChanges, _resets));
    }
}

