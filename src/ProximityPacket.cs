namespace AirPodsTray;

/// <summary>單邊耳機的狀態。Battery 為 0–100（廣播只提供 10% 一格），未知時為 null。</summary>
public sealed record Pod(int? Battery, bool Charging, bool InEar)
{
    /// <summary>目前封包缺少電量時，記錄畫面沿用的讀值來自哪個時間。</summary>
    public DateTime? CachedAt { get; init; }
    public int? LiveBattery => CachedAt == null ? Battery : null;
}

public sealed record PodsState(
    ushort Model, Pod Left, Pod Right, int? CaseBattery, bool CaseCharging, bool BothInCase, bool LidOpen)
{
    public int InEarCount => (Left.InEar ? 1 : 0) + (Right.InEar ? 1 : 0);
    /// <summary>只有當電量來自較早的廣播時才記錄其時間，避免被當成即時讀值。</summary>
    public DateTime? CachedCaseAt { get; init; }
}

/// <summary>解析 AirPods 的藍牙低功耗廣播（Apple 廠商資料，類型 0x07）。</summary>
public static class ProximityPacket
{
    public const ushort AppleCompanyId = 0x004C;
    public const byte Type = 0x07;
    public const byte PayloadLength = 0x19;
    private const int TotalLength = PayloadLength + 2;

    public static PodsState? Parse(ReadOnlySpan<byte> data)
    {
        // data[2] == 1 才是已配對後的狀態廣播；配對模式的欄位排列不同。
        if (data.Length != TotalLength || data[0] != Type || data[1] != PayloadLength || data[2] != 0x01)
            return null;

        var model = (ushort)(data[3] | data[4] << 8);
        byte status = data[5], pods = data[6], box = data[7], lid = data[8];

        // 封包以「發送的那一邊」和「另一邊」描述，再由 bit 5 判斷發送的是不是左耳。
        var fromLeft = (status & 0x20) != 0;
        // 發送的那一邊放在盒中時（bit 6），兩個「在耳中」旗標的意義會對調。
        var senderInCase = (status & 0x40) != 0;
        var (senderEar, otherEar) = senderInCase ? (0x08, 0x02) : (0x02, 0x08);
        var sender = MakePod(pods & 0x0F, (box & 0x10) != 0, (status & senderEar) != 0);
        var other = MakePod(pods >> 4, (box & 0x20) != 0, (status & otherEar) != 0);

        return new PodsState(
            model,
            Left: fromLeft ? sender : other,
            Right: fromLeft ? other : sender,
            CaseBattery: Percent(box & 0x0F),
            CaseCharging: (box & 0x40) != 0,
            BothInCase: (status & 0x04) != 0,
            LidOpen: (lid & 0x08) == 0);
    }

    // 充電中就一定在盒裡，不可能戴著。
    private static Pod MakePod(int level, bool charging, bool inEar) =>
        new(Percent(level), charging, inEar && !charging);

    private static int? Percent(int nibble) => nibble <= 10 ? nibble * 10 : null;
}
