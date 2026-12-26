namespace AirPodsTray;

/// <summary>使用者設定。儲存位置由 SettingsStore 決定。</summary>
public sealed class AppSettings
{
    public bool AutoPause { get; set; } = true;
    public bool PopupOnLidOpen { get; set; } = true;
    public bool LowBatteryAlert { get; set; } = true;
    /// <summary>戴著耳機時播放無聲音訊，避免安靜一陣子後開頭被吃掉。</summary>
    public bool KeepAwake { get; set; }

    public bool CheckForUpdates { get; set; } = true;

    // 在同一個資料夾寫完再取代，避免寫到一半失敗時截斷現有設定。
    internal void SaveTo(string path)
    {
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllLines(temp, Format());
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error("清除暫存設定", ex);
            }
        }
    }

    /// <summary>看不懂的行一律略過，保留預設值。</summary>
    public static AppSettings Parse(IEnumerable<string> lines)
    {
        var s = new AppSettings();
        foreach (var line in lines)
        {
            var parts = line.Split('=', 2);
            if (parts.Length != 2 || !bool.TryParse(parts[1].Trim(), out var value)) continue;
            switch (parts[0].Trim())
            {
                case nameof(AutoPause): s.AutoPause = value; break;
                case nameof(PopupOnLidOpen): s.PopupOnLidOpen = value; break;
                case nameof(LowBatteryAlert): s.LowBatteryAlert = value; break;
                case nameof(KeepAwake): s.KeepAwake = value; break;
                case nameof(CheckForUpdates): s.CheckForUpdates = value; break;
            }
        }
        return s;
    }

    public string[] Format() =>
    [
        $"{nameof(AutoPause)}={AutoPause}",
        $"{nameof(PopupOnLidOpen)}={PopupOnLidOpen}",
        $"{nameof(LowBatteryAlert)}={LowBatteryAlert}",
        $"{nameof(KeepAwake)}={KeepAwake}",
        $"{nameof(CheckForUpdates)}={CheckForUpdates}",
    ];
}
