using LSMDisplayResizer.Logging;

namespace LSMDisplayResizer;

internal static class Program
{
    private const string MutexName = @"Local\LSMDisplayResizer.SingleInstance";
    private const string ActivateEventName = @"Local\LSMDisplayResizer.Activate";

    [STAThread]
    private static void Main(string[] args)
    {
        Mutex mutex;
        bool createdNew;
        try
        {
            mutex = new Mutex(initiallyOwned: true, MutexName, out createdNew);
        }
        catch (UnauthorizedAccessException)
        {
            return; // läuft bereits mit Administratorrechten – diese Instanz kommt nicht an den Mutex heran
        }
        using var _ = mutex;
        if (!createdNew)
        {
            // Beim Autostart (z. B. HKLM- und HKCU-Eintrag gleichzeitig) still beenden,
            // bei manuellem Start die laufende Instanz ihre Einstellungen öffnen lassen.
            if (!args.Contains(Settings.Autostart.Argument, StringComparer.OrdinalIgnoreCase)) SignalRunningInstance();
            return;
        }

        try
        {
            Directory.CreateDirectory(AppInfo.DataDirectory);
        }
        catch
        {
            // Ohne Datenordner läuft die App trotzdem (nur ohne Log-Datei / Speicherung).
        }
        Log.Initialize(AppInfo.LogFile);

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("Unbehandelter Fehler (UI-Thread)", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Log.Error("Unbehandelter Fehler", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("Unbeobachteter Task-Fehler", e.Exception);
            e.SetObserved();
        };

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        using var activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        using var context = new TrayApplicationContext(activateEvent);
        Application.Run(context);

        Log.Info("Beendet");
    }

    /// <summary>Eine zweite Instanz bittet die laufende, ihr Einstellungsfenster zu öffnen.</summary>
    private static void SignalRunningInstance()
    {
        try
        {
            using var evt = EventWaitHandle.OpenExisting(ActivateEventName);
            evt.Set();
        }
        catch
        {
            Localization.L.Configure(new Settings.SettingsStore(AppInfo.SettingsFile).Load().Language);
            MessageBox.Show(Localization.L.F("{0} läuft bereits (Symbol im Infobereich unten rechts).", AppInfo.Name),
                AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
