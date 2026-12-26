using Microsoft.Win32;

namespace AirPodsTray;

/// <summary>開機自動啟動（目前使用者的 Run 登錄項目）。</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string Name = "AirPodsTray";

    private static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool Enabled
    {
        get
        {
            try
            {
                using var run = Registry.CurrentUser.OpenSubKey(RunKey);
                using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
                return IsActive(run?.GetValue(Name) as string, Command, approved?.GetValue(Name) as byte[]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Log.Error("讀取開機設定", ex);
                return false;
            }
        }
        set
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            if (!value)
            {
                run.DeleteValue(Name, throwOnMissingValue: false);
                return;
            }
            run.SetValue(Name, Command);
            // 使用者若曾在工作管理員停用，要一併清除，否則寫了也不會啟動。
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

    /// <summary>程式搬家後，舊的啟動項目會指向不存在的檔案；啟動時自動改到現在的位置。</summary>
    public static void RepairIfMoved()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (run?.GetValue(Name) is string command && IsBroken(command, File.Exists))
            {
                using var writable = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (writable != null && Equals(writable.GetValue(Name), command)) writable.SetValue(Name, Command);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Error("修復開機設定", ex);
        }
    }

    /// <summary>啟動項目指向這支程式，而且沒有在工作管理員被停用（第一個位元組為奇數）。</summary>
    public static bool IsActive(string? command, string expected, byte[]? approved) =>
        string.Equals(command, expected, StringComparison.OrdinalIgnoreCase)
        && !(approved is { Length: > 0 } && (approved[0] & 1) == 1);

    public static bool IsBroken(string command, Func<string, bool> exists) => !exists(command.Trim('"'));
}
