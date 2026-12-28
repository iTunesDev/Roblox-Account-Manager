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
                // copy: true keeps the text on the clipboard after this app closes, without the
                // flush that SetText does (the flush is the part that most often hits a busy clipboard).
                Clipboard.SetDataObject(text, true);
                return true;
            }
            catch (COMException) { }
            catch (ExternalException) { }
            Thread.Sleep(100);
        }
        return false;
    }
}
