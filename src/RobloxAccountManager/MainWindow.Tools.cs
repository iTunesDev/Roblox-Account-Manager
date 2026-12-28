using System.Windows;
using RobloxAccountManager.Models;
using RobloxAccountManager.Services;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace RobloxAccountManager;

/// <summary>Account tools: change passwords, set the About text, Robux totals and the debug log.</summary>
public partial class MainWindow
{
    // ---------------------------------------------------------------- passwords

    /// <summary>Details panel: change this account's password to the typed one, or a random one if left empty.</summary>
    private async void OnChangePassword(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not Account a) return;
        var typed = NewPasswordBox.Password;
        if (typed.Length > 0 && typed.Length < 8) { SetStatus("Roblox passwords need at least 8 characters."); return; }
        if (!ConfirmPasswordChange(1)) return;
        if (await ChangePasswordAsync(a, typed.Length > 0 ? typed : null)) NewPasswordBox.Password = "";
    }

    /// <summary>Multi-select: give every selected account a new random password.</summary>
    private async void OnBulkRandomPasswords(object sender, RoutedEventArgs e)
    {
        var accounts = Selected();
        if (accounts.Count == 0) { SetStatus("Select accounts first."); return; }
        if (!ConfirmPasswordChange(accounts.Count)) return;
        var ok = 0;
        for (var i = 0; i < accounts.Count; i++)
        {
            SetStatus($"Changing passwords ({i + 1}/{accounts.Count})...");
            if (await ChangePasswordAsync(accounts[i], null, quiet: true)) ok++;
            if (i < accounts.Count - 1) await Task.Delay(1500);
        }
        SetStatus($"Changed {ok} of {accounts.Count} password(s). New passwords are in the Vault." +
                  (ok < accounts.Count ? " Check the accounts that failed on roblox.com." : ""));
    }

    private bool ConfirmPasswordChange(int count) =>
        MessageBox.Show(
            (count == 1 ? "Change this account's password?" : $"Give {count} accounts new random passwords?") +
            "\n\nThe new password is saved in the Vault. Roblox signs the account out everywhere else, " +
            "so any open Roblox window for it will disconnect.",
            "Change password", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    private async Task<bool> ChangePasswordAsync(Account a, string? newPassword, bool quiet = false)
    {
        if (!a.HasPassword)
        {
            if (!quiet) SetStatus($"Save {a.Title}'s current password in the Vault first. Roblox asks for it to change it.");
            return false;
        }
        var next = newPassword ?? CredentialGenerator.NewPassword();
        try
        {
            DebugLog.Write($"Changing password for {a.Username}");
            var newCookie = await _api.ChangePasswordAsync(a.Cookie, a.Password, next);
            a.Password = next;
            if (newCookie != null) a.Cookie = newCookie;
            Save();
            if (newCookie == null && await _api.GetAuthenticatedUserAsync(a.Cookie) == null)
            {
                a.Status = AccountStatus.Invalid;
                if (!quiet) SetStatus($"Changed {a.Title}'s password (saved in the Vault). Press \"Sign in again\" to log it back in.");
                return true;
            }
            if (!quiet) SetStatus($"Changed {a.Title}'s password. The new one is saved in the Vault.");
            return true;
        }
        catch (Exception ex)
        {
            DebugLog.Write($"Password change failed for {a.Username}: {ex.Message}");
            SetStatus($"{a.Title}: {ex.Message}");
            return false;
        }
    }

    // ---------------------------------------------------------------- about text

    private async void OnSetAbout(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is Account a) await SetAboutAsync(new List<Account> { a }, AboutBox.Text);
    }

    private async void OnBulkAbout(object sender, RoutedEventArgs e) => await SetAboutAsync(Selected(), BulkAboutBox.Text);

    private async Task SetAboutAsync(List<Account> accounts, string text)
    {
        if (accounts.Count == 0) { SetStatus("Select accounts first."); return; }
        if (text.Length > 1000) { SetStatus("Roblox allows up to 1000 characters."); return; }
        var ok = 0;
        string? filtered = null;
        for (var i = 0; i < accounts.Count; i++)
        {
            SetStatus($"Updating About ({i + 1}/{accounts.Count})...");
            try
            {
                var saved = await _api.SetDescriptionAsync(accounts[i].Cookie, text);
                if (saved != text) filtered = saved;
                ok++;
            }
            catch (Exception ex)
            {
                DebugLog.Write($"About update failed for {accounts[i].Username}: {ex.Message}");
                SetStatus($"{accounts[i].Title}: {ex.Message}");
            }
            if (i < accounts.Count - 1) await Task.Delay(1000);
        }
        SetStatus($"Updated About on {ok} of {accounts.Count} account(s)." + (filtered != null ? " Roblox filtered some words." : ""));
    }

    // ---------------------------------------------------------------- debug log

    private void OnDebugToggle(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        DebugLog.Enabled = DebugBox.IsChecked == true;
        _data.Settings.DebugLog = DebugLog.Enabled;
        Save();
        if (DebugLog.Enabled) DebugLog.Write($"Debug log on (version {Updater.CurrentVersion})");
        SetStatus(DebugLog.Enabled ? "Debug log is on. It's saved as debug.log in the data folder." : "Debug log is off.");
    }
}
