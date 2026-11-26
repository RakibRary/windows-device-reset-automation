using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace BreakFix.Core.Security;

/// <summary>Thrown when a vault password is wrong (or the vault file is damaged).</summary>
public sealed class VaultPasswordException : Exception
{
    public VaultPasswordException(string message) : base(message) { }
}

/// <summary>
/// A small password-protected container for the sensitive parts of a backup — Wi-Fi keys and
/// BitLocker recovery passwords — so they never sit in plaintext in the backup folder or zip.
/// The rest of the backup stays a normal folder that Explorer can open.
///
/// File layout ("Secrets.bfvault"):
///   "BFVAULT1" | iterations (int32 LE) | salt (16) | nonce (12) | tag (16) | ciphertext
/// The plaintext is an in-memory zip of named entries. Key = PBKDF2-SHA256(password, salt),
/// cipher = AES-256-GCM, so a wrong password or any tampering fails authentication.
/// </summary>
public static class SecretVault
{
    public const string FileName = "Secrets.bfvault";
    public const int MinPasswordLength = 8;

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("BFVAULT1");
    private const int Iterations = 600_000;
    private const int SaltSize = 16, NonceSize = 12, TagSize = 16, KeySize = 32;

    public static string PathIn(string folder) => Path.Combine(folder, FileName);

    /// <summary>Returns null if the password is acceptable, else a reason to show the user.</summary>
    public static string? ValidateNewPassword(string password, string confirm)
    {
        if (password.Length < MinPasswordLength)
            return $"Use at least {MinPasswordLength} characters.";
        if (password != confirm)
            return "The two passwords don't match.";
        return null;
    }

    /// <summary>Decrypts and returns all entries. Throws <see cref="VaultPasswordException"/> on a wrong password.</summary>
    public static Dictionary<string, byte[]> Read(string vaultPath, string password)
    {
        byte[] blob = File.ReadAllBytes(vaultPath);
        int header = Magic.Length + 4 + SaltSize + NonceSize + TagSize;
        if (blob.Length < header || !blob.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new VaultPasswordException("This is not a PC Deployment Toolkit secrets file.");

        int pos = Magic.Length;
        int iterations = BitConverter.ToInt32(blob, pos); pos += 4;
        var salt = blob.AsSpan(pos, SaltSize).ToArray(); pos += SaltSize;
        var nonce = blob.AsSpan(pos, NonceSize).ToArray(); pos += NonceSize;
        var tag = blob.AsSpan(pos, TagSize).ToArray(); pos += TagSize;
        var cipher = blob.AsSpan(pos).ToArray();

        byte[] key = DeriveKey(password, salt, iterations);
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain, Magic);
        }
        catch (CryptographicException)
        {
            throw new VaultPasswordException("Wrong password for the secrets vault.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        return Unpack(plain);
    }

    /// <summary>
    /// Adds or replaces entries. If the vault already exists the password must match it.
    /// Entries whose name starts with <paramref name="replacePrefix"/> are removed first, so a
    /// re-export doesn't leave stale items behind.
    /// </summary>
    public static void Write(string vaultPath, string password,
        IEnumerable<KeyValuePair<string, byte[]>> entries, string? replacePrefix = null)
    {
        var all = File.Exists(vaultPath) ? Read(vaultPath, password) : new Dictionary<string, byte[]>();

        if (replacePrefix is not null)
            foreach (var name in all.Keys.Where(k => k.StartsWith(replacePrefix, StringComparison.OrdinalIgnoreCase)).ToList())
                all.Remove(name);

        foreach (var (name, data) in entries)
            all[name] = data;

        byte[] plain = Pack(all);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] nonce = RandomNumberGenerator.GetBytes(NonceSize);
        byte[] tag = new byte[TagSize];
        byte[] cipher = new byte[plain.Length];
        byte[] key = DeriveKey(password, salt, Iterations);
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plain, cipher, tag, Magic);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(vaultPath))!);
        string tmp = vaultPath + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(Magic);
            fs.Write(BitConverter.GetBytes(Iterations));
            fs.Write(salt);
            fs.Write(nonce);
            fs.Write(tag);
            fs.Write(cipher);
        }
        File.Move(tmp, vaultPath, overwrite: true);
    }

    /// <summary>Checks a password against an existing vault without returning its contents.</summary>
    public static bool CheckPassword(string vaultPath, string password)
    {
        try
        {
            Read(vaultPath, password);
            return true;
        }
        catch (VaultPasswordException)
        {
            return false;
        }
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations,
            HashAlgorithmName.SHA256, KeySize);

    private static byte[] Pack(Dictionary<string, byte[]> entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in entries)
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var s = e.Open();
                s.Write(data);
            }
        }
        return ms.ToArray();
    }

    private static Dictionary<string, byte[]> Unpack(byte[] plain)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(plain);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (var e in zip.Entries)
        {
            using var s = e.Open();
            using var buf = new MemoryStream();
            s.CopyTo(buf);
            result[e.FullName] = buf.ToArray();
        }
        return result;
    }
}
