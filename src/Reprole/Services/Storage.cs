using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>
/// Saves accounts and settings under %APPDATA%\Reprole.
/// Accounts (which contain login cookies) are encrypted with Windows DPAPI, so the file can only
/// be read by the same Windows user on the same PC, and optionally with a master password too.
/// </summary>
public static class Storage
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Reprole.Accounts.v1");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Reprole");

    private static string AccountsPath => Path.Combine(Folder, "accounts.dat");
    private static string SettingsPath => Path.Combine(Folder, "settings.json");
    private static string ClientsPath => Path.Combine(Folder, "clients.json");
    private static string SessionPath => Path.Combine(Folder, "session.json");

    // ----- Accounts -----
    //
    // accounts.dat is always encrypted with Windows DPAPI (only this Windows user on this PC can
    // open it). With a master password, the accounts are first encrypted with AES-256-GCM using a
    // key made from the password (PBKDF2-SHA256, 600,000 rounds), so other programs running as you
    // can't read them without the password either.

    private static readonly byte[] PasswordMagic = Encoding.ASCII.GetBytes("RPRLMP1\0");
    public const int PasswordIterations = 600_000;

    private static byte[]? _masterKey;
    private static byte[]? _masterSalt;
    private static int _masterIterations;

    /// <summary>True while a master password is set and unlocked.</summary>
    public static bool HasMasterPassword => _masterKey != null;

    /// <summary>The unlocked key, for handing to the new version after an automatic update.</summary>
    public static byte[]? MasterKeyForHandoff => _masterKey?.ToArray();

    public static bool AccountsFileExists => File.Exists(AccountsPath);

    /// <summary>Whether accounts.dat is protected by a master password (and so needs unlocking).</summary>
    public static bool AccountsNeedPassword()
    {
        if (!File.Exists(AccountsPath)) return false;
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(AccountsPath), Entropy, DataProtectionScope.CurrentUser);
        return plain.AsSpan().StartsWith(PasswordMagic);
    }

    /// <summary>How long removed accounts can be restored from "Recently removed".</summary>
    public static readonly TimeSpan KeepRemovedFor = TimeSpan.FromDays(30);

    /// <summary>
    /// Recently removed accounts. They're saved in accounts.dat with the others (so they're encrypted
    /// the same way) and dropped for good after <see cref="KeepRemovedFor"/>.
    /// </summary>
    public static List<Account> Removed { get; private set; } = new();

    public static List<Account> LoadAccounts()
    {
        if (!File.Exists(AccountsPath)) return new();
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(AccountsPath), Entropy, DataProtectionScope.CurrentUser);
        if (plain.AsSpan().StartsWith(PasswordMagic))
        {
            if (_masterKey == null) throw new InvalidOperationException("The accounts are locked with a master password.");
            plain = DecryptWithKey(plain, _masterKey, out _, out _);
        }
        var all = JsonSerializer.Deserialize<List<Account>>(plain, Json) ?? new();
        Removed = all.Where(a => a.RemovedAt != null && !RemovedExpired(a)).ToList();
        return all.Where(a => a.RemovedAt == null).ToList();
    }

    private static bool RemovedExpired(Account a) => a.RemovedAt is { } at && DateTime.Now - at > KeepRemovedFor;

    /// <summary>Saves the accounts, plus the recently removed ones that haven't expired.</summary>
    public static void SaveAccounts(IEnumerable<Account> accounts)
    {
        Removed.RemoveAll(RemovedExpired);
        var list = accounts.Where(a => a.RemovedAt == null).Concat(Removed).ToList();
        var plain = JsonSerializer.SerializeToUtf8Bytes(list, Json);
        if (_masterKey != null) plain = EncryptWithKey(plain, _masterKey, _masterSalt!, _masterIterations);
        var encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        WriteAtomic(AccountsPath, encrypted);
    }

    /// <summary>Unlocks accounts.dat with the master password. Slow on purpose (about half a second).</summary>
    public static bool TryUnlock(string password)
    {
        var inner = ReadInner();
        if (inner == null) return false;
        var (salt, iterations) = ReadHeader(inner);
        var key = DeriveKey(password, salt, iterations);
        return TryUnlockWithKey(key);
    }

    /// <summary>Unlocks with an already-derived key (handed over by the previous version after an update).</summary>
    public static bool TryUnlockWithKey(byte[] key)
    {
        var inner = ReadInner();
        if (inner == null) return false;
        try
        {
            DecryptWithKey(inner, key, out var salt, out var iterations);
            _masterKey = key;
            _masterSalt = salt;
            _masterIterations = iterations;
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Checks a password against the current master password (for changing or removing it).</summary>
    public static bool CheckPassword(string password) =>
        _masterKey != null &&
        CryptographicOperations.FixedTimeEquals(DeriveKey(password, _masterSalt!, _masterIterations), _masterKey);

    /// <summary>Sets (or changes) the master password and re-saves the accounts with it.</summary>
    public static void SetMasterPassword(string password, IEnumerable<Account> accounts)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = DeriveKey(password, salt, PasswordIterations);
        var (oldKey, oldSalt, oldIterations) = (_masterKey, _masterSalt, _masterIterations);
        (_masterKey, _masterSalt, _masterIterations) = (key, salt, PasswordIterations);
        try { SaveAccounts(accounts); }
        catch
        {
            (_masterKey, _masterSalt, _masterIterations) = (oldKey, oldSalt, oldIterations);
            throw;
        }
        // Daily copies saved before there was a password would still open without one.
        DeleteBackupsWithoutPassword();
    }

    /// <summary>Removes the master password (accounts stay protected by DPAPI).</summary>
    public static void RemoveMasterPassword(IEnumerable<Account> accounts)
    {
        var (oldKey, oldSalt, oldIterations) = (_masterKey, _masterSalt, _masterIterations);
        (_masterKey, _masterSalt, _masterIterations) = (null, null, 0);
        try { SaveAccounts(accounts); }
        catch
        {
            (_masterKey, _masterSalt, _masterIterations) = (oldKey, oldSalt, oldIterations);
            throw;
        }
    }

    /// <summary>Moves accounts.dat aside (kept, not deleted) so Reprole can start with no accounts.</summary>
    public static string SetAccountsFileAside(string reason)
    {
        var aside = Path.Combine(Folder, $"accounts.{reason}-{DateTime.Now:yyyyMMdd-HHmmss}.dat");
        File.Move(AccountsPath, aside);
        return aside;
    }

    // ----- Automatic backups -----
    //
    // Once a day, accounts.dat is copied as it is (so still encrypted, with the master password
    // too if one was set) to Backups\accounts-yyyy-MM-dd.dat. The last 7 are kept.

    public static string BackupsFolder => Path.Combine(Folder, "Backups");
    public const int KeepDailyBackups = 7;

    public sealed record AutoBackup(string Path, DateTime When, bool BeforeRestore);

    /// <summary>Makes today's copy of the accounts if there isn't one yet, and deletes old ones.</summary>
    public static void DailyBackup()
    {
        try
        {
            if (!File.Exists(AccountsPath)) return;
            Directory.CreateDirectory(BackupsFolder);
            var today = Path.Combine(BackupsFolder, $"accounts-{DateTime.Now:yyyy-MM-dd}.dat");
            if (!File.Exists(today)) CopyAtomic(AccountsPath, today);

            var backups = ListBackups();
            foreach (var old in backups.Where(b => !b.BeforeRestore).Skip(KeepDailyBackups)
                         .Concat(backups.Where(b => b.BeforeRestore && DateTime.Now - b.When > TimeSpan.FromDays(KeepDailyBackups))))
                try { File.Delete(old.Path); } catch (IOException) { }
        }
        catch (Exception) { /* backups are best-effort */ }
    }

    /// <summary>The automatic backups, newest first.</summary>
    public static List<AutoBackup> ListBackups()
    {
        var list = new List<AutoBackup>();
        if (!Directory.Exists(BackupsFolder)) return list;
        foreach (var file in Directory.GetFiles(BackupsFolder, "accounts-*.dat"))
        {
            var name = Path.GetFileNameWithoutExtension(file)["accounts-".Length..];
            var beforeRestore = name.EndsWith("-before-restore", StringComparison.Ordinal);
            if (beforeRestore) name = name[..^"-before-restore".Length];
            if (DateTime.TryParseExact(name, new[] { "yyyy-MM-dd", "yyyy-MM-dd-HHmmss" }, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var when))
                list.Add(new AutoBackup(file, beforeRestore ? when : File.GetLastWriteTime(file), beforeRestore));
        }
        return list.OrderByDescending(b => b.When).ToList();
    }

    /// <summary>
    /// How many accounts a backup holds. Null if it can't be opened on this PC; -1 if it was saved
    /// with a different master password (it opens with that password after restoring).
    /// </summary>
    public static int? CountBackup(string path)
    {
        try
        {
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            if (plain.AsSpan().StartsWith(PasswordMagic))
            {
                if (_masterKey == null) return -1;
                try { plain = DecryptWithKey(plain, _masterKey, out _, out _); }
                catch (CryptographicException) { return -1; }
            }
            var all = JsonSerializer.Deserialize<List<Account>>(plain, Json) ?? new();
            return all.Count(a => a.RemovedAt == null);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Puts a backup back as the saved accounts. The current accounts are kept as a
    /// "before restore" backup first. Reprole must restart (without saving) afterwards.
    /// </summary>
    public static void RestoreBackup(string path)
    {
        Directory.CreateDirectory(BackupsFolder);
        if (File.Exists(AccountsPath))
            CopyAtomic(AccountsPath, Path.Combine(BackupsFolder, $"accounts-{DateTime.Now:yyyy-MM-dd-HHmmss}-before-restore.dat"));
        CopyAtomic(path, AccountsPath);
    }

    private static void DeleteBackupsWithoutPassword()
    {
        foreach (var b in ListBackups())
        {
            try
            {
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(b.Path), Entropy, DataProtectionScope.CurrentUser);
                if (!plain.AsSpan().StartsWith(PasswordMagic)) File.Delete(b.Path);
            }
            catch (Exception) { }
        }
    }

    private static void CopyAtomic(string from, string to)
    {
        var tmp = to + ".tmp";
        File.Copy(from, tmp, overwrite: true);
        File.Move(tmp, to, overwrite: true);
    }

    private static byte[]? ReadInner()
    {
        if (!File.Exists(AccountsPath)) return null;
        var plain = ProtectedData.Unprotect(File.ReadAllBytes(AccountsPath), Entropy, DataProtectionScope.CurrentUser);
        return plain.AsSpan().StartsWith(PasswordMagic) ? plain : null;
    }

    // Layout: magic(8) | iterations(4) | salt(16) | nonce(12) | tag(16) | ciphertext
    private const int HeaderSize = 8 + 4 + 16 + 12 + 16;

    private static (byte[] Salt, int Iterations) ReadHeader(byte[] data)
    {
        if (data.Length < HeaderSize) throw new CryptographicException("The accounts file is damaged.");
        var iterations = BitConverter.ToInt32(data, 8);
        return (data[12..28], iterations);
    }

    private static byte[] EncryptWithKey(byte[] plain, byte[] key, byte[] salt, int iterations)
    {
        var output = new byte[HeaderSize + plain.Length];
        PasswordMagic.CopyTo(output, 0);
        BitConverter.GetBytes(iterations).CopyTo(output, 8);
        salt.CopyTo(output, 12);
        var nonce = RandomNumberGenerator.GetBytes(12);
        nonce.CopyTo(output, 28);
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plain, output.AsSpan(HeaderSize), output.AsSpan(40, 16));
        return output;
    }

    private static byte[] DecryptWithKey(byte[] data, byte[] key, out byte[] salt, out int iterations)
    {
        (salt, iterations) = ReadHeader(data);
        var plain = new byte[data.Length - HeaderSize];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(data.AsSpan(28, 12), data.AsSpan(HeaderSize), data.AsSpan(40, 16), plain);
        return plain;
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);

    public static AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Json) ?? new();
        }
        catch (JsonException) { /* fall back to defaults */ }
        return new();
    }

    public static void SaveSettings(AppSettings settings) =>
        WriteAtomic(SettingsPath, JsonSerializer.SerializeToUtf8Bytes(settings, Json));

    /// <summary>Clients that were running, so they can be recognised after a restart.</summary>
    public static List<SavedClient> LoadClients()
    {
        try
        {
            if (File.Exists(ClientsPath))
                return JsonSerializer.Deserialize<List<SavedClient>>(File.ReadAllText(ClientsPath), Json) ?? new();
        }
        catch (JsonException) { }
        return new();
    }

    public static void SaveClients(List<SavedClient> clients)
    {
        try { WriteAtomic(ClientsPath, JsonSerializer.SerializeToUtf8Bytes(clients, Json)); }
        catch (IOException) { }
    }

    /// <summary>The accounts that were running last time, to offer reopening them after a PC restart.</summary>
    public static LastSession LoadSession()
    {
        try
        {
            if (File.Exists(SessionPath))
                return JsonSerializer.Deserialize<LastSession>(File.ReadAllText(SessionPath), Json) ?? new();
        }
        catch (JsonException) { }
        return new();
    }

    public static void SaveSession(LastSession session)
    {
        try { WriteAtomic(SessionPath, JsonSerializer.SerializeToUtf8Bytes(session, Json)); }
        catch (IOException) { }
    }

    private static void WriteAtomic(string path, byte[] data)
    {
        Directory.CreateDirectory(Folder);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>Which accounts were playing, and where, the last time Reprole was running.</summary>
public sealed class LastSession
{
    public DateTime SavedAt { get; set; }

    /// <summary>Saved as Windows was shutting down, restarting or signing out.</summary>
    public bool EndedWithWindows { get; set; }

    public List<SessionEntry> Clients { get; set; } = new();
}

public sealed class SessionEntry
{
    public long UserId { get; set; }

    /// <summary>Where to send it back to (null: the Roblox home screen).</summary>
    public JoinTarget? Target { get; set; }

    /// <summary>Last time its client was seen running.</summary>
    public DateTime LastSeen { get; set; }
}
