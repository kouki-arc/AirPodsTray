using System.Text;
using Microsoft.Win32;

namespace AirPodsTray;

/// <summary>從 Windows 的藍牙配對資料讀出已配對的 Apple 耳機（型號代碼與名稱）。</summary>
public static class PairedAirPods
{
    // 型號、顯示名稱和圖集共用同一份對照表。相同外形不必重複載入圖檔。
    internal sealed record ModelInfo(string Name, string Artwork, string? ShortName = null);
    private static readonly Dictionary<ushort, ModelInfo> Models = new()
    {
        [0x2002] = new("AirPods", "Classic"),
        [0x200F] = new("AirPods 2", "Classic"),
        [0x2013] = new("AirPods 3", "Third"),
        [0x2019] = new("AirPods 4", "Fourth"),
        [0x201B] = new("AirPods 4 (ANC)", "Fourth"),
        [0x200E] = new("AirPods Pro", "Pro"),
        [0x2014] = new("AirPods Pro 2", "Pods"),
        [0x2024] = new("AirPods Pro 2 (USB-C)", "Pods", "AirPods Pro 2"),
        [0x2027] = new("AirPods Pro 3", "Pro3"),
    };

    internal static ModelInfo? Lookup(ushort model) => Models.GetValueOrDefault(model);
    internal static bool IsSupported(ushort model) => Models.ContainsKey(model);
    public static string ModelName(ushort model) => Lookup(model)?.Name ?? "AirPods";

    public static Dictionary<ushort, HashSet<string>> Read()
    {
        var devices = new Dictionary<ushort, HashSet<string>>();
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices");
        foreach (var key in root?.GetSubKeyNames() ?? [])
        {
            using var device = root!.OpenSubKey(key);
            if (device?.GetValue("VID") is not int vid || vid != ProximityPacket.AppleCompanyId) continue;
            if (device.GetValue("PID") is not int pid || pid is < 0 or > ushort.MaxValue) continue;
            if (!devices.TryGetValue((ushort)pid, out var names))
                devices[(ushort)pid] = names = new(StringComparer.OrdinalIgnoreCase);
            // Name 是耳機自己的名稱，FriendlyName 是在 Windows 裡重新命名後的名稱。
            foreach (var value in new[] { "Name", "FriendlyName" })
                if (device.GetValue(value) is byte[] raw && Encoding.UTF8.GetString(raw).TrimEnd('\0') is { Length: > 0 } name)
                    names.Add(name);
        }
        return devices;
    }

    /// <summary>只接受指定型號的輸出。兩種型號若有相同名稱，就無法安全判斷。</summary>
    public static bool MatchesOutput(IReadOnlyDictionary<ushort, HashSet<string>> devices, ushort model, string output)
    {
        // Windows 可能顯示「耳機 (2- 我的 AirPods Stereo)」。用完整名稱比對，
        // 避免 AirPods 也命中 AirPods Pro，或一個字母的暱稱命中喇叭。
        if (!devices.TryGetValue(model, out var names) || !names.Any(Matches)) return false;
        return !devices.Any(d => d.Key != model && d.Value.Any(Matches));

        bool Matches(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var endpoint = output.AsSpan().Trim();
            if (SameName(endpoint, name)) return true;
            int open = endpoint.IndexOf('(');
            if (open < 0 || endpoint[^1] != ')') return false;
            var device = endpoint[(open + 1)..^1].Trim();
            if (SameName(device, name)) return true;
            int prefix = device.IndexOf("- ");
            return prefix > 0 && int.TryParse(device[..prefix], out _) && SameName(device[(prefix + 2)..], name);
        }

        static bool SameName(ReadOnlySpan<char> text, string name)
        {
            if (!text.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return false;
            var suffix = text[name.Length..];
            return suffix.IsEmpty || suffix.Equals(" Stereo", StringComparison.OrdinalIgnoreCase) ||
                suffix.Equals(" Hands-Free AG Audio", StringComparison.OrdinalIgnoreCase);
        }
    }
}
