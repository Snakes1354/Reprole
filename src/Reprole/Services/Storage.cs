using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>
/// Saves accounts and settings under %APPDATA%\Reprole.
/// Accounts (which contain login cookies) are encrypted with Windows DPAPI,
/// so the file can only be read by the same Windows user on the same PC.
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

    public static List<Account> LoadAccounts()
    {
        if (!File.Exists(AccountsPath)) return new();
        var encrypted = File.ReadAllBytes(AccountsPath);
        var plain = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<List<Account>>(plain, Json) ?? new();
    }

    public static void SaveAccounts(IEnumerable<Account> accounts)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(accounts.ToList(), Json);
        var encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        WriteAtomic(AccountsPath, encrypted);
    }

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

    private static void WriteAtomic(string path, byte[] data)
    {
        Directory.CreateDirectory(Folder);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }
}
