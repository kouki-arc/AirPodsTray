using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth.Advertisement;

namespace AirPodsTray;

/// <summary>被動接收 AirPods 的藍牙低功耗廣播。</summary>
public sealed class BluetoothAdvertisementSource : IAdvertisementSource
{
    private readonly BluetoothLEAdvertisementWatcher _watcher;
    private readonly Action<PodsState, int, ulong> _onPacket;

    public BluetoothAdvertisementSource(Action<PodsState, int, ulong> onPacket)
    {
        _onPacket = onPacket;

        // 只讓 Windows 回報 AirPods 狀態廣播，其他藍牙封包不會喚醒這支程式。
        byte[] prefix = [ProximityPacket.AppleCompanyId & 0xFF, ProximityPacket.AppleCompanyId >> 8,
                         ProximityPacket.Type, ProximityPacket.PayloadLength];
        var filter = new BluetoothLEAdvertisementFilter();
        filter.BytePatterns.Add(new BluetoothLEAdvertisementBytePattern(0xFF, 0, prefix.AsBuffer()));

        _watcher = new BluetoothLEAdvertisementWatcher(filter) { ScanningMode = BluetoothLEScanningMode.Passive };
        _watcher.Received += OnReceived;
    }

    public ScanStatus Status => _watcher.Status switch
    {
        BluetoothLEAdvertisementWatcherStatus.Created => ScanStatus.Created,
        BluetoothLEAdvertisementWatcherStatus.Started => ScanStatus.Running,
        _ => ScanStatus.Stopped,
    };

    public void Start() => _watcher.Start();

    public void Stop()
    {
        _watcher.Received -= OnReceived;
        _watcher.Stop();
    }

    private void OnReceived(BluetoothLEAdvertisementWatcher _, BluetoothLEAdvertisementReceivedEventArgs e)
    {
        foreach (var data in e.Advertisement.GetManufacturerDataByCompanyId(ProximityPacket.AppleCompanyId))
            if (ProximityPacket.Parse(data.Data.ToArray()) is { } state)
                _onPacket(state, e.RawSignalStrengthInDBm, e.BluetoothAddress);
    }
}
