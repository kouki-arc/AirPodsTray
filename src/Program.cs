namespace AirPodsTray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--install-update", var token, var parent])
        {
            if (UpdatePackage.WaitForParent(token, parent) is { } package) UpdateRestart.Apply(package);
            return;
        }

        using (var instance = new SingleInstance("AirPodsTray"))
        {
            if (!instance.IsFirst)
            {
                instance.NotifyFirst();
                return;
            }

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => Log.Error("UI", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            {
                if (e.ExceptionObject is Exception ex) Log.Error("Fatal", ex);
            };

            ApplicationConfiguration.Initialize();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            using var app = new TrayApp();
            instance.OnNotified(app.RequestFlyout);
            if (args is ["--updated" or "--restored", var id] && Guid.TryParseExact(id, "N", out _))
                SynchronizationContext.Current!.Post(_ =>
                {
                    UpdateRestart.Ready(id);
                    if (args[0] == "--restored")
                        MessageBox.Show("更新未完成，已還原並重新啟動原版。請確認資料夾可以寫入，稍後再試。",
                            "AirPodsTray", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }, null);
            Application.Run(app);
        }
    }
}
