using System.Diagnostics;

namespace AirPodsTray;

internal static class UpdateRestart
{
    private static string EventName(string id) => @"Local\AirPodsTray.Ready." + id;

    internal static bool Signal(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _) ||
            !EventWaitHandle.TryOpenExisting(EventName(id), out var ready)) return false;
        using (ready) return ready.Set();
    }

    internal static void Ready(string id)
    {
        if (!Signal(id)) return;
        _ = UpdatePackage.CleanupAfterRestartAsync(id);
    }

    internal static void Apply(UpdatePackage package)
    {
        using (package)
        {
            try { package.Install((exe, id) => StartAndWait(exe, id)); }
            catch (Exception e)
            {
                if (e is AggregateException)
                {
                    MessageBox.Show(e.Message, "AirPodsTray 需要手動復原", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                try
                {
                    package.RestartPrevious();
                }
                catch (Exception)
                {
                    MessageBox.Show("請手動啟動原版 AirPodsTray.exe。", "AirPodsTray");
                }
            }
        }
    }

    private static ProcessStartInfo StartInfo(string exe) => new(exe)
    {
        WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false
    };

    internal static void StartAndWait(string exe, string id, bool installer = false, bool restored = false)
    {
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, EventName(id), out var created);
        if (!created) throw new IOException("無法建立新的更新事件。");
        var info = StartInfo(exe);
        info.ArgumentList.Add(installer ? "--install-update" : restored ? "--restored" : "--updated");
        info.ArgumentList.Add(id);
        if (installer) info.ArgumentList.Add(Environment.ProcessId.ToString());
        using var process = Process.Start(info) ?? throw new IOException("新版無法啟動。");
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(30))
        {
            if (ready.WaitOne(100)) return;
            if (process.HasExited) throw new IOException("新版未完成啟動。");
        }
        // 只停止這次剛啟動、在時限內未就緒的子程序。
        if (!process.HasExited) process.Kill();
        process.WaitForExit(5000);
        throw new TimeoutException("新版啟動逾時。");
    }
}
