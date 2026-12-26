namespace AirPodsTray;

/// <summary>把非預期的錯誤寫到程式旁的 error.log，方便事後查原因。</summary>
public static class Log
{
    private const long MaxBytes = 256 * 1024;
    private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "error.log");
    private static readonly object Gate = new();
    private static string? _last;

    public static void Error(string where, Exception ex)
    {
        lock (Gate)
        {
            // 每 5 秒重複發生的同一個錯誤只記一次，避免塞爆檔案。
            var text = $"{where}: {ex}";
            if (text == _last) return;
            _last = text;
            try
            {
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* 資料夾不可寫入，只能放棄 */ }
        }
    }
}
