namespace AirPodsTray;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var instance = new SingleInstance("AirPodsTray");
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
        var app = new TrayApp();
        instance.OnNotified(app.RequestFlyout);
        Application.Run(app);
    }
}
