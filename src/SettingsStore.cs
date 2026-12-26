using System.Security.Cryptography;
using System.Text;

namespace AirPodsTray;

/// <summary>免安裝版優先使用程式旁的設定檔。無寫入權限時，分使用者、安裝目錄儲存。</summary>
internal sealed class SettingsStore
{
    private readonly string _portable;
    private readonly string? _userFile;
    private readonly string? _welcomeMarker;
    private bool _useUserFile;
    internal bool UsesPersonalFolder => _useUserFile;

    public SettingsStore() : this(AppContext.BaseDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)) { }

    internal SettingsStore(string directory, string localData)
    {
        _portable = Path.Combine(directory, "settings.ini");
        if (string.IsNullOrWhiteSpace(localData)) return;
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)).ToUpperInvariant();
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder)))[..24];
        _userFile = Path.Combine(localData, "AirPodsTray", "Profiles", id, "settings.ini");
        _welcomeMarker = Path.Combine(localData, "AirPodsTray", "welcome.seen");
    }

    /// <summary>每位使用者最多提示一次。無法記錄時略過，不讓提示阻擋啟動。</summary>
    internal bool TryShowWelcome(bool autoStart)
    {
        if (autoStart || _welcomeMarker == null || _useUserFile || File.Exists(_portable) ||
            File.Exists(_userFile) || File.Exists(_welcomeMarker)) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_welcomeMarker)!);
            using var marker = File.Open(_welcomeMarker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    public AppSettings Load()
    {
        // 已使用個人設定時優先讀回，避免重開後又讀到程式旁的唯讀舊檔。
        _useUserFile = _userFile != null && File.Exists(_userFile);
        try
        {
            if (_useUserFile) return AppSettings.Parse(File.ReadAllLines(_userFile!));
            if (File.Exists(_portable)) return AppSettings.Parse(File.ReadAllLines(_portable));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("讀取設定", ex);
        }
        return new AppSettings();
    }

    /// <summary>首次成功改存個人資料夾時回傳 true，供介面提示。</summary>
    public bool Save(AppSettings settings)
    {
        if (!_useUserFile)
        {
            try
            {
                settings.SaveTo(_portable);
                return false;
            }
            catch (UnauthorizedAccessException) when (_userFile != null && !IsPortableInUse())
            {
                // 一般 I/O 錯誤（例如磁碟已滿）由呼叫端提示，避免任意切換存檔位置。
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_userFile!)!);
        settings.SaveTo(_userFile!);
        var switched = !_useUserFile;
        _useUserFile = true;
        return switched;
    }

    // Windows 取代被其他程式鎖住的檔案也可能回報拒絕存取。
    // 只在失敗時嘗試獨佔讀取，避免暫時的鎖定讓免安裝版永久改道。
    private bool IsPortableInUse()
    {
        if (!File.Exists(_portable)) return false;
        try
        {
            using var probe = File.OpenHandle(_portable, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
