using System.IO;
using System.Windows;
using RobloxAccountManager.Services;

namespace RobloxAccountManager;

public partial class App : Application
{
    private SingleInstance? _single;
    private bool _started;

    private static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxAccountManager");

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) =>
        {
            // Don't vanish without a word: log it, tell the user, keep going.
            LogCrash(args.Exception);
            args.Handled = true;
            try
            {
                MessageBox.Show($"Something went wrong:\n\n{args.Exception.Message}\n\nDetails were saved to crash.log in the app's data folder.",
                    "Roblox Account Manager", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
            // A failure while the window is being built leaves nothing on screen: exit cleanly so the app can be reopened.
            if (!_started) Shutdown();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => { if (args.ExceptionObject is Exception ex) LogCrash(ex); };

        var dataFolder = DataFolder;
        _single = new SingleInstance(dataFolder);
        if (!_single.IsFirst)
        {
            if (ReplaceOlderCopy())
            {
                // An older version was running (usually hidden in the tray). It has gone, so we take over.
                _single.Dispose();
                _single = new SingleInstance(dataFolder);
            }
            if (!_single.IsFirst)
            {
                // Same version already running (e.g. a preset shortcut was double-clicked): hand over and quit.
                _single.Forward(e.Args.Length == 0 ? new[] { "--show" } : e.Args);
                if (_single.WaitForAnswer(TimeSpan.FromSeconds(4)))
                {
                    Shutdown();
                    return;
                }
                // No answer: the other copy got stuck (usually half-closed with no window left).
                // End it and start normally instead of silently doing nothing.
                if (!_single.TakeOver())
                {
                    MessageBox.Show("Another copy of Roblox Account Manager is still running and couldn't be closed. " +
                                    "End \"RobloxAccountManager\" in Task Manager, then open the app again.",
                        "Roblox Account Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
                    Shutdown();
                    return;
                }
            }
        }

        var window = new MainWindow(e.Args);
        MainWindow = window;
        var single = _single;
        _single.Listen(args => Dispatcher.BeginInvoke(() =>
        {
            // Only answered once the window's thread is alive and handling it.
            single.Answer();
            window.HandleArgs(args);
        }));
        if (!SystemIntegration.IsStartup(e.Args)) window.Show();
        else window.StartHidden();
        _started = true;
    }

    /// <summary>
    /// If the copy already running is an older version, asks it to quit (or ends it if it's too old to
    /// understand) so this newer one can start. Returns true if an older copy was closed.
    /// </summary>
    private bool ReplaceOlderCopy()
    {
        var me = Environment.ProcessId;
        var mine = Updater.CurrentVersion;
        var older = new List<System.Diagnostics.Process>();
        foreach (var name in new[] { "RobloxAccountManager", "RobloxAccountManager.old" })
        {
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(name))
            {
                if (p.Id == me) { p.Dispose(); continue; }
                Version? theirs = null;
                try { Version.TryParse(p.MainModule?.FileVersionInfo.FileVersion, out theirs); } catch { }
                if (theirs == null || new Version(theirs.Major, theirs.Minor, Math.Max(0, theirs.Build)) < mine) older.Add(p);
                else p.Dispose();
            }
        }
        if (older.Count == 0) return false;

        _single!.Forward(new[] { "--exit-for-update" });
        foreach (var p in older)
        {
            using (p)
            {
                try
                {
                    if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(3000); }
                }
                catch { }
            }
        }
        return true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
        // Safety net: if anything keeps the process alive after the window is gone, end it, so the
        // next launch doesn't find a copy with no window that ignores it.
        new Thread(() => { Thread.Sleep(5000); Environment.Exit(e.ApplicationExitCode); }) { IsBackground = true }.Start();
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.AppendAllText(Path.Combine(DataFolder, "crash.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] v{Updater.CurrentVersion}\n{ex}\n\n");
        }
        catch { }
    }
}
