using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Veil.Net;
using Veil.UI;

namespace Veil;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var options = LaunchOptions.Parse(args);

        // Elevated helper mode: add the hosts entry and exit.
        if (options.AddHostsEntry is not null)
            return LoopbackDomain.AddHostsEntry(options.AddHostsEntry);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Log.Start(options.Verbose);
        Settings.Load();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        Application.ThreadException += (_, e) => Log.Error("Unhandled UI exception", e.Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Warn("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

        using var instance = new Mutex(false, @"Local\Veil.SingleInstance");
        if (!TryAcquire(instance))
        {
            Dialogs.Info("Veil is already running. Look for its icon in the notification area (system tray).");
            return 1;
        }

        try
        {
            Application.Run(new TrayApp(options));
        }
        finally
        {
            instance.ReleaseMutex();
        }

        return 0;
    }

    /// <summary>Waits briefly, so a restart can start before the previous copy has fully exited.</summary>
    private static bool TryAcquire(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(TimeSpan.FromSeconds(10));
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }
}
