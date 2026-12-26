using Microsoft.Win32;

namespace AirPodsTray;

public static class Theme
{
    public static readonly Color Good = Color.FromArgb(52, 199, 89);
    public static readonly Color Low = Color.FromArgb(255, 69, 58);

    public static bool TaskbarIsLight => Read("SystemUsesLightTheme");
    public static bool AppsAreLight => Read("AppsUseLightTheme");

    private static bool Read(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue(name) is int v && v != 0;
    }
}
