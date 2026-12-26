using System.Reflection;
using System.Runtime.InteropServices;

namespace AirPodsTray;

/// <summary>只使用固定欄位和內建機型名稱。畫面與剪貼簿共用同一份快照。</summary>
internal sealed class DiagnosticSnapshot
{
    internal static string Version { get; } = ReadVersion();
    internal static string Product => $"AirPodsTray v{Version}";
    internal IReadOnlyList<(string Label, string Value)> Rows { get; }
    internal string Text { get; }

    private static string ReadVersion()
    {
        var assembly = typeof(DiagnosticSnapshot).Assembly;
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return info?.Split('+')[0] ?? assembly.GetName().Version!.ToString(3);
    }

    internal DiagnosticSnapshot(PodsState? state, WaitingReason waiting, int? pairedModels,
        AppSettings settings, bool streaming, bool personalSettings)
    {
        var scanning = waiting == WaitingReason.BluetoothUnavailable ? "無法使用" : "執行中";
        var paired = pairedModels is { } n ? $"已配對 {n} 種機型" : "無法讀取配對";
        var product = state == null ? null : PairedAirPods.Lookup(state.Model);
        var headset = state == null ? FlyoutForm.WaitingText(waiting).Title
            : $"{product?.Name ?? "AirPods"} · {FlyoutForm.Status(state)}";
        var box = state?.CachedCaseAt == null ? state?.CaseBattery : null;
        var levels = $"左 {Level(state?.Left.LiveBattery)}   右 {Level(state?.Right.LiveBattery)}   盒 {Level(box)}";
        var sound = streaming ? "執行中" : settings.KeepAwake ? "已開啟，等待耳機輸出" : "已關閉";
        Rows = new (string, string)[]
        {
            ("系統", $"Windows {RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()} · 組建 {Environment.OSVersion.Version.Build}"),
            ("藍牙掃描", $"{scanning} · {paired}"),
            ("耳機", headset),
            ("即時電量", levels),
            ("自動暫停", settings.AutoPause ? "已開啟" : "已關閉"),
            ("無聲串流", sound),
            ("設定位置", personalSettings ? "個人資料夾" : "程式資料夾"),
        };
        Text = Product + Environment.NewLine +
            string.Join(Environment.NewLine, Rows.Select(r => $"{r.Label}  {r.Value}"));

        static string Level(int? level) => level is { } value ? $"{value}%" : "--";
    }
}

