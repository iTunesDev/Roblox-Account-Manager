using System.IO;

namespace RobloxAccountManager.Services;

/// <summary>
/// Roblox stops a second client by checking for a named singleton object at startup.
/// If this app owns that object first, every client that starts afterwards runs normally
/// side by side. Nothing in the Roblox client is modified.
/// Must be enabled BEFORE the first Roblox window opens.
/// </summary>
public sealed class MultiInstance : IDisposable
{
    private static readonly string[] Names = { "ROBLOX_singletonEvent", "ROBLOX_singletonMutex" };
    private readonly List<Mutex> _held = new();

    public bool IsEnabled => _held.Count > 0;

    /// <summary>Returns false if a Roblox client already owns the lock (close Roblox and try again).</summary>
    public bool Enable()
    {
        if (IsEnabled) return true;
        var ok = false;
        foreach (var name in Names)
        {
            try
            {
                var m = new Mutex(true, name, out var createdNew);
                if (createdNew) { _held.Add(m); ok = true; }
                else m.Dispose();
            }
            catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException)
            {
                // A Roblox window that's already open made this name as a different kind of object
                // (it uses an event). Before this was caught, reopening the app while Roblox was
                // still running crashed it at startup.
            }
        }
        return ok;
    }

    public void Disable()
    {
        foreach (var m in _held)
        {
            try { m.ReleaseMutex(); } catch { }
            m.Dispose();
        }
        _held.Clear();
    }

    public void Dispose() => Disable();
}
