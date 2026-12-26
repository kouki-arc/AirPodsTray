using Windows.Devices.Enumeration;
using Windows.Media.Control;
using Windows.Media.Devices;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace AirPodsTray;

/// <summary>透過 Windows 的媒體控制暫停／繼續。這裡不建立任何音訊串流。</summary>
public sealed class SystemMedia(Func<string, bool> matchesOutput) : IMediaControl
{
    private (string Id, string Name) _output = ("", "");

    // 同一個瀏覽器的多個分頁可能共用 App ID，直接保存真正暫停的工作階段。
    private sealed class Session(GlobalSystemMediaTransportControlsSession session) : IMediaSession
    {
        public async Task<bool> PauseIfPlayingAsync() =>
            session.GetPlaybackInfo()?.PlaybackStatus == Status.Playing && await session.TryPauseAsync();

        public async Task ResumeIfPausedAsync()
        {
            if (session.GetPlaybackInfo()?.PlaybackStatus == Status.Paused) await session.TryPlayAsync();
        }
    }

    public async Task<IReadOnlyList<IMediaSession>> SessionsAsync()
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        return manager.GetSessions().Select(s => (IMediaSession)new Session(s)).ToList();
    }

    private static string DefaultOutput => MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);

    public async Task<string?> AirPodsOutputAsync()
    {
        var id = DefaultOutput;
        if (string.IsNullOrEmpty(id)) return null;
        if (id != _output.Id)
        {
            var info = await DeviceInformation.CreateFromIdAsync(id);
            if (info == null || id != DefaultOutput) return null;
            _output = (id, info.Name);
        }
        return IsCurrentAirPodsOutput(id) ? id : null;
    }

    // 每次實際控制媒體前再確認輸出裝置沒有改變，且名稱仍符合追蹤中的型號。
    public bool IsCurrentAirPodsOutput(string id) =>
        id == _output.Id && id == DefaultOutput && matchesOutput(_output.Name);
}
