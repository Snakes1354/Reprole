using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Reprole.Models;

namespace Reprole.Services;

/// <summary>
/// Password-protected backups of the account list, for moving accounts to another PC
/// (the normal accounts file can only be opened on the PC that saved it).
/// Encrypted with AES-256-GCM; the key is derived from the password with PBKDF2-SHA256.
/// </summary>
public static class Backup
{
    private const int Iterations = 300_000;

    private sealed record BackupFile(int Version, int Iterations, string Salt, string Nonce, string Tag, string Data);

    public static void Export(string path, IEnumerable<Account> accounts, string password)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(accounts.ToList());
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[plain.Length];

        using (var aes = new AesGcm(DeriveKey(password, salt, Iterations), tag.Length))
            aes.Encrypt(nonce, plain, cipher, tag);

        var file = new BackupFile(1, Iterations, Convert.ToBase64String(salt), Convert.ToBase64String(nonce),
            Convert.ToBase64String(tag), Convert.ToBase64String(cipher));
        File.WriteAllText(path, JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static List<Account> Import(string path, string password)
    {
        BackupFile file;
        try
        {
            file = JsonSerializer.Deserialize<BackupFile>(File.ReadAllText(path))
                   ?? throw new InvalidDataException();
        }
        catch (JsonException)
        {
            throw new InvalidDataException("That file isn't a Reprole backup.");
        }

        var salt = Convert.FromBase64String(file.Salt);
        var nonce = Convert.FromBase64String(file.Nonce);
        var tag = Convert.FromBase64String(file.Tag);
        var cipher = Convert.FromBase64String(file.Data);
        var plain = new byte[cipher.Length];

        try
        {
            using var aes = new AesGcm(DeriveKey(password, salt, file.Iterations), tag.Length);
            aes.Decrypt(nonce, cipher, tag, plain);
        }
        catch (CryptographicException)
        {
            throw new InvalidDataException("Wrong password, or the backup file is damaged.");
        }

        return JsonSerializer.Deserialize<List<Account>>(plain) ?? new();
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);
}
