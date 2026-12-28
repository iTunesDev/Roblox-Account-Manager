using System.Runtime.InteropServices;
using System.Windows;

namespace RobloxAccountManager.Services;

/// <summary>
/// Copies text even when another program briefly has the clipboard open (clipboard history,
/// antivirus, remote-desktop tools). WPF's Clipboard.SetText fails straight away with
/// CLIPBRD_E_CANT_OPEN in that case; this retries for about a second first.
/// </summary>
public static class ClipboardHelper
{
    public static bool TrySetText(string text)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                // copy: false skips the "flush" step (SetText always does it). The flush re-opens the
                // clipboard a second time and is what fails when another program grabs it in between.
                // Without it the text stays available while this app is open, which is all we need:
                // copied secrets are wiped after a minute anyway.
                Clipboard.SetDataObject(text, false);
                return true;
            }
            catch (COMException) { }
            catch (ExternalException) { }
            Thread.Sleep(100);
        }
        return false;
    }
}
