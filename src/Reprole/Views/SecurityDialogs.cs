using System.Windows;
using Reprole.Models;
using Reprole.Services;

namespace Reprole.Views;

/// <summary>Setting, changing and removing the master password.</summary>
public static class SecurityDialogs
{
    private const int MinLength = 8;

    /// <summary>Asks for a new master password (twice) and protects the accounts with it.</summary>
    public static bool SetMasterPassword(Window owner, IEnumerable<Account> accounts, bool changing = false)
    {
        var title = changing ? "Change master password" : "Set master password";
        var password = InputDialog.Ask(owner, title,
            $"Choose a master password (at least {MinLength} characters). You'll type it each time Reprole starts.\n\n" +
            "If you forget it, your saved accounts can't be recovered, so you'd have to add them again. " +
            "Consider exporting a backup too (Settings → Backup).",
            isPassword: true);
        if (password == null) return false;
        if (password.Length < MinLength)
        {
            MessageBox.Show(owner, $"Use at least {MinLength} characters.", title);
            return false;
        }
        if (InputDialog.Ask(owner, title, "Type the master password again:", isPassword: true) != password)
        {
            MessageBox.Show(owner, "The passwords didn't match. Nothing was changed.", title);
            return false;
        }

        try
        {
            var list = accounts.ToList();
            RunSlow(owner, () => Storage.SetMasterPassword(password, list));
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, $"Couldn't save the accounts with the new password: {ex.Message}", title,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        ActivityLog.Add(ActivityType.Info, changing ? "Master password changed." : "Master password set.");
        MessageBox.Show(owner, changing
                ? "Master password changed."
                : "Your saved logins are now protected by your master password. You'll be asked for it when Reprole starts.",
            title, MessageBoxButton.OK, MessageBoxImage.Information);
        return true;
    }

    /// <summary>Checks the current password, then asks for a new one.</summary>
    public static bool ChangeMasterPassword(Window owner, IEnumerable<Account> accounts) =>
        CheckCurrent(owner, "Change master password") && SetMasterPassword(owner, accounts, changing: true);

    /// <summary>Checks the current password, then removes it.</summary>
    public static bool RemoveMasterPassword(Window owner, IEnumerable<Account> accounts)
    {
        const string title = "Remove master password";
        if (!CheckCurrent(owner, title)) return false;
        if (MessageBox.Show(owner,
                "Remove the master password? Your accounts stay encrypted for your Windows user, but other programs " +
                "running as you could read them again.", title, MessageBoxButton.YesNo, MessageBoxImage.Warning)
            != MessageBoxResult.Yes) return false;
        try
        {
            Storage.RemoveMasterPassword(accounts.ToList());
        }
        catch (Exception ex)
        {
            MessageBox.Show(owner, $"Couldn't save the accounts: {ex.Message}", title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        ActivityLog.Add(ActivityType.Info, "Master password removed.");
        return true;
    }

    private static bool CheckCurrent(Window owner, string title)
    {
        var current = InputDialog.Ask(owner, title, "Enter your current master password:", isPassword: true);
        if (current == null) return false;
        var ok = false;
        RunSlow(owner, () => ok = Storage.CheckPassword(current));
        if (!ok) MessageBox.Show(owner, "That's not the current master password.", title, MessageBoxButton.OK, MessageBoxImage.Warning);
        return ok;
    }

    /// <summary>Runs the (deliberately slow) password work with a wait cursor.</summary>
    private static void RunSlow(Window owner, Action work)
    {
        var cursor = owner.Cursor;
        owner.Cursor = System.Windows.Input.Cursors.Wait;
        try { work(); }
        finally { owner.Cursor = cursor; }
    }
}
