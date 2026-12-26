using AirPodsTray;
using Xunit;

public sealed class KeepAwakeTests : IDisposable
{
    private sealed class Media : IMediaControl
    {
        public string? Output = "A";
        public TaskCompletionSource<string?>? Delayed;
        public int Queries;
        public Task<string?> AirPodsOutputAsync()
        {
            Queries++;
            return Delayed?.Task ?? Task.FromResult(Output);
        }
        public bool IsCurrentAirPodsOutput(string id) => Output == id;
        public Task<IReadOnlyList<IMediaSession>> SessionsAsync() => throw new InvalidOperationException();
    }

    private sealed class Stream(Media media) : ISilentStream
    {
        public string? Bound;
        public bool Running => Bound != null;
        public bool Refuse, Disposed;
        public int Starts, Stops;
        public Action? DuringStart;
        public void Start()
        {
            if (Disposed || Running || media.Output == null) throw new InvalidOperationException();
            if (Refuse) return;
            Starts++;
            Bound = media.Output;
            DuringStart?.Invoke();
        }
        public void Stop()
        {
            if (Disposed) throw new ObjectDisposedException(nameof(Stream));
            if (Running) Stops++;
            Bound = null;
        }
        public void Dispose() { Stop(); Disposed = true; }
    }

    private readonly Media _media = new();
    private readonly Stream _stream;
    private readonly KeepAwake _awake;

    public KeepAwakeTests()
    {
        _stream = new Stream(_media);
        _awake = new KeepAwake(_media, _stream);
    }

    public void Dispose() => _awake.Dispose();
    private Task Check() => _awake.UpdateAsync(true, true);

    [Fact]
    public async Task SpeakerAndSecondAirPodsNeverKeepOldStream()
    {
        await Check();
        await Check();
        Assert.Equal("A", _stream.Bound);
        _media.Output = "B";
        await Check();
        Assert.Equal("B", _stream.Bound);
        Assert.Equal((2, 1), (_stream.Starts, _stream.Stops));
        _media.Output = null;
        await Check();
        Assert.False(_awake.Running);
        _media.Output = "A";
        await Check();
        await Check();
        Assert.Equal((3, 2), (_stream.Starts, _stream.Stops));
    }

    [Fact]
    public async Task OldEndpointIsReleasedBeforeSlowNewQueryReturns()
    {
        await Check();
        _media.Delayed = new();
        _media.Output = null;
        var pending = Check();
        Assert.False(_stream.Running);
        _media.Delayed.SetResult("A");
        await pending;
        Assert.False(_stream.Running);
    }

    [Theory]
    [InlineData("off")]
    [InlineData("removed")]
    [InlineData("unpaired")]
    [InlineData("suspend")]
    [InlineData("exit")]
    public async Task StopInvalidatesPendingWork(string reason)
    {
        await Check();
        _media.Delayed = new();
        var pending = Check();
        switch (reason)
        {
            case "off": await _awake.UpdateAsync(false, true); break;
            case "removed": await _awake.UpdateAsync(true, false); break;
            case "unpaired": _awake.Reset(); break;
            case "suspend": _awake.SetSuspended(true); break;
            case "exit": _awake.Dispose(); break;
        }
        Assert.False(_stream.Running);
        _media.Delayed.SetResult("A");
        await pending;
        Assert.Equal((1, 1), (_stream.Starts, _stream.Stops));
        Assert.False(_stream.Running);
    }

    [Fact]
    public async Task ResumeRequiresFreshWearingState()
    {
        await Check();
        _awake.SetSuspended(true);
        await Check();
        Assert.Equal(1, _media.Queries);
        _awake.SetSuspended(false);
        await _awake.UpdateAsync(true, false);
        Assert.False(_awake.Running);
        await Check();
        await Check();
        Assert.Equal((2, 1), (_stream.Starts, _stream.Stops));
    }

    [Fact]
    public async Task LateFailedQueryCannotStopANewerStream()
    {
        var late = _media.Delayed = new();
        var pending = Check();
        _media.Delayed = null;
        _media.Output = "B";
        await Check();
        late.SetException(new IOException("stale lookup"));
        await pending;
        Assert.Equal("B", _stream.Bound);
        Assert.Equal((1, 0), (_stream.Starts, _stream.Stops));
    }

    [Fact]
    public async Task LookupFailureReleasesExistingStreamAndCanRetry()
    {
        await Check();
        _media.Delayed = new();
        _media.Delayed.SetException(new IOException("unavailable"));
        await Assert.ThrowsAsync<IOException>(Check);
        Assert.False(_awake.Running);
        _media.Delayed = null;
        await Check();
        Assert.Equal((2, 1), (_stream.Starts, _stream.Stops));
    }

    [Fact]
    public async Task RefusedOrLostAudioCanRecoverWithoutDuplicatingStreams()
    {
        _stream.Refuse = true;
        await Check();
        Assert.False(_awake.Running);
        _stream.Refuse = false;
        await Check();
        _stream.Stop(); // 模擬補送音訊時裝置被移除
        await Check();
        await Check();
        Assert.Equal((2, 1), (_stream.Starts, _stream.Stops));
    }

    [Fact]
    public async Task ChangingOutputDuringActivationImmediatelyReleasesIt()
    {
        _stream.DuringStart = () => _media.Output = null;
        await Check();
        Assert.False(_stream.Running);
        Assert.Equal((1, 1), (_stream.Starts, _stream.Stops));
    }

    [Fact]
    public async Task RepeatedSwitchesBalanceStartsAndStops()
    {
        for (var i = 0; i < 1000; i++)
        {
            _media.Output = "A"; await Check();
            _media.Output = "B"; await Check();
            _media.Output = null; await Check();
        }
        Assert.Equal((2000, 2000), (_stream.Starts, _stream.Stops));
    }
}
