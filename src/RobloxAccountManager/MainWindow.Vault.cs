using System.Windows;
using System.Windows.Threading;
using RobloxAccountManager.Models;
using RobloxAccountManager.Services;
using RobloxAccountManager.Views;

namespace RobloxAccountManager;

/// <summary>Password vault: saved logins per account, copy with auto-clearing clipboard, and re-login.</summary>
public partial class MainWindow
{
    private DispatcherTimer? _clipboardTimer;

    private void RefreshVault()
    {
        var q = VaultSearch.Text.Trim();
        VaultList.ItemsSource = _accounts
            .Where(a => q.Length == 0 || a.Title.Contains(q, StringComparison.OrdinalIgnoreCase) || a.LoginName.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderBy(a => a.Title)
            .ToList();
    }

    private void OnVaultSearch(object sender, RoutedEventArgs e) => RefreshVault();

    private void OnVaultEdited(object sender, RoutedEventArgs e) { if (!_loading) Save(); }

    private void OnCopyLogin(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not Account a) return;
        var login = string.IsNullOrWhiteSpace(a.LoginName) ? a.Username : a.LoginName;
        SetStatus(ClipboardHelper.TrySetText(login) ? $"Copied login for {a.Title}." : ClipboardBusy);
    }

    private void OnCopyPassword(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not Account a) return;
        if (!a.HasPassword) { SetStatus($"No password saved for {a.Title}."); return; }
        if (!CopySecret(a.Password)) return;
        SetStatus($"Copied {a.Title}'s password. It clears from the clipboard in 30 seconds.");
    }

    private void OnCopyCookie(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Account a) CopyCookies(new[] { a });
    }

    /// <summary>Copies the cookies of the selected accounts, one per line (the format "Import cookies" reads).</summary>
    private void OnCopySelectedCookies(object sender, RoutedEventArgs e) => CopyCookies(Selected());

    private void CopyCookies(IList<Account> accounts)
    {
        var withCookie = accounts.Where(a => !string.IsNullOrWhiteSpace(a.Cookie)).ToList();
        if (withCookie.Count == 0) { SetStatus(accounts.Count == 0 ? "Select an account first." : "No cookie saved for that account."); return; }
        if (!CopySecret(string.Join(Environment.NewLine, withCookie.Select(a => a.Cookie)), seconds: 60)) return;
        var who = withCookie.Count == 1 ? $"{withCookie[0].Title}'s cookie" : $"{withCookie.Count} cookies";
        SetStatus($"Copied {who}. It clears from the clipboard in 60 seconds. Anyone with it can use the account, so never share it.");
    }

    private void OnGeneratePassword(object sender, RoutedEventArgs e)
    {
        if (!CopySecret(CredentialGenerator.NewPassword())) return;
        SetStatus("Copied a new strong password. It clears from the clipboard in 30 seconds.");
    }

    /// <summary>Copies text and wipes it from the clipboard <paramref name="seconds"/> later, unless something else was copied meanwhile.</summary>
    private const string ClipboardBusy = "Couldn't copy: another program is using the clipboard. Try again in a moment.";

    /// <summary>Returns false if the clipboard stayed busy.</summary>
    private bool CopySecret(string secret, int seconds = 30)
    {
        if (!ClipboardHelper.TrySetText(secret)) { SetStatus(ClipboardBusy); return false; }
        _clipboardTimer?.Stop();
        _clipboardTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _clipboardTimer.Tick += (_, _) =>
        {
            _clipboardTimer?.Stop();
            try { if (Clipboard.ContainsText() && Clipboard.GetText() == secret) Clipboard.Clear(); } catch { }
        };
        _clipboardTimer.Start();
        return true;
    }

    /// <summary>Opens the login page with the vault's details filled in, then replaces the account's saved session.</summary>
    private async void OnSignInAgain(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not Account a) return;
        var login = string.IsNullOrWhiteSpace(a.LoginName) ? a.Username : a.LoginName;
        var w = new LoginWindow(prefillUser: login, prefillPass: a.Password) { Owner = this };
        if (w.ShowDialog() != true || w.Cookie == null) return;

        RobloxUser? user;
        try { user = await _api.GetAuthenticatedUserAsync(w.Cookie); }
        catch (Exception ex) { SetStatus($"Couldn't sign {a.Title} back in: {ex.Message}"); return; }
        if (user == null) { SetStatus("That sign-in didn't work."); return; }
        if (user.Id != a.UserId)
        {
            SetStatus($"You signed in as {user.Name}, not {a.Username}, so it was added as a separate account.");
            await AddFromLoginWindowAsync(w);
            return;
        }
        a.Cookie = w.Cookie;
        a.Status = AccountStatus.Valid;
        a.LastValidated = DateTime.Now;
        if (!string.IsNullOrEmpty(w.CapturedPassword)) a.Password = w.CapturedPassword!;
        if (!string.IsNullOrWhiteSpace(w.CapturedLogin)) a.LoginName = w.CapturedLogin!;
        Save();
        SetStatus($"Refreshed {a.Title}'s login.");
    }
}
