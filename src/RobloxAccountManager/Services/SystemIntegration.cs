using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace RobloxAccountManager.Services;

/// <summary>Start-with-Windows, desktop shortcuts and the command line the app understands.</summary>
public static class SystemIntegration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "RobloxAccountManager";

    public static string ExePath => Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;

    public static void SetStartWithWindows(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(RunValue, $"\"{ExePath}\" --startup");
        else key.DeleteValue(RunValue, throwOnMissingValue: false);
    }

    /// <summary>Creates a shortcut on the desktop that launches a preset (the app opens it, or tells the running copy to).</summary>
    public static string CreatePresetShortcut(string presetName, Guid presetId)
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var safe = string.Concat(presetName.Split(Path.GetInvalidFileNameChars()));
        var path = Path.Combine(desktop, $"{(safe.Length == 0 ? "Preset" : safe)} (Roblox).lnk");

        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host isn't available.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = ExePath;
            link.Arguments = $"--preset {presetId}";
            link.WorkingDirectory = Path.GetDirectoryName(ExePath);
            link.IconLocation = ExePath + ",0";
            link.Description = $"Launch the \"{presetName}\" preset";
            link.Save();
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
        return path;
    }

    public static Guid? PresetFromArgs(string[] args)
    {
        var i = Array.IndexOf(args, "--preset");
        return i >= 0 && i + 1 < args.Length && Guid.TryParse(args[i + 1], out var id) ? id : null;
    }

    public static bool IsStartup(string[] args) => args.Contains("--startup");
}

/// <summary>
/// Keeps a single copy of the app running. A second launch (e.g. a preset shortcut) hands its
/// command line to the first copy and exits. If the first copy doesn't answer (it got stuck while
/// closing), the second copy ends it and takes over, so the app can always be reopened.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\RobloxAccountManager.App";
    private const string EventName = @"Local\RobloxAccountManager.Activate";
    private const string AckName = @"Local\RobloxAccountManager.Ack";
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _event;
    private readonly EventWaitHandle _ack;
    private readonly string _argsFile;
    private RegisteredWaitHandle? _wait;

    public bool IsFirst { get; private set; }

    public SingleInstance(string dataFolder)
    {
        _mutex = new Mutex(false, MutexName);
        IsFirst = TryOwn(TimeSpan.Zero);
        _event = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        _ack = new EventWaitHandle(false, EventResetMode.AutoReset, AckName);
        Directory.CreateDirectory(dataFolder);
        _argsFile = Path.Combine(dataFolder, "pending-args.txt");
    }

    private bool TryOwn(TimeSpan timeout)
    {
        try { return _mutex.WaitOne(timeout); }
        // The previous copy ended without letting go (crash or killed). The lock is ours now.
        catch (AbandonedMutexException) { return true; }
    }

    /// <summary>Called from the second copy: pass our arguments to the running one.</summary>
    public void Forward(string[] args)
    {
        _ack.Reset();
        File.WriteAllText(_argsFile, string.Join("\n", args));
        _event.Set();
    }

    /// <summary>
    /// Called from the second copy after <see cref="Forward"/>: true if the running copy's window
    /// picked the message up within <paramref name="timeout"/>.
    /// </summary>
    public bool WaitForAnswer(TimeSpan timeout) => _ack.WaitOne(timeout);

    /// <summary>
    /// The running copy didn't answer: end it (it's stuck) and become the running copy ourselves.
    /// Returns true if we now hold the lock.
    /// </summary>
    public bool TakeOver()
    {
        var me = Environment.ProcessId;
        foreach (var name in new[] { "RobloxAccountManager", "RobloxAccountManager.old" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                using (p)
                {
                    if (p.Id == me) continue;
                    try { p.Kill(); p.WaitForExit(3000); } catch { }
                }
            }
        }
        try { File.Delete(_argsFile); } catch { }
        IsFirst = TryOwn(TimeSpan.FromSeconds(3));
        return IsFirst;
    }

    /// <summary>Called from the first copy: tell the second copy its message arrived.</summary>
    public void Answer() { try { _ack.Set(); } catch { } }

    /// <summary>Called from the first copy: run <paramref name="onActivate"/> whenever another copy forwards to us.</summary>
    public void Listen(Action<string[]> onActivate)
    {
        _wait = ThreadPool.RegisterWaitForSingleObject(_event, (_, _) =>
        {
            string[] args = Array.Empty<string>();
            try
            {
                if (File.Exists(_argsFile))
                {
                    args = File.ReadAllText(_argsFile).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    File.Delete(_argsFile);
                }
            }
            catch { }
            onActivate(args);
        }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _wait = null;
        if (IsFirst) { try { _mutex.ReleaseMutex(); } catch { } }
        IsFirst = false;
        _mutex.Dispose();
        _event.Dispose();
        _ack.Dispose();
    }
}
