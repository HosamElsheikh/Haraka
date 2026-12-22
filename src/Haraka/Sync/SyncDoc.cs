using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Haraka;

/// <summary>A value and when it was set (UTC ticks; 0 = before this PC was connected).</summary>
public sealed record Stamped(string? V, long T);

/// <summary>
/// What one PC adds to your progress. Only that PC ever writes it, so two PCs never overwrite each other; everyone's
/// progress is all of these together (<see cref="Merge"/>), in whatever order they arrive.
/// </summary>
public sealed class DeviceDoc
{
    public string Id { get; set; } = "";
    public string Machine { get; set; } = "";
    public long Revision { get; set; }
    public Dictionary<string, long> Counts { get; set; } = new();
    public Dictionary<string, Stamped> Values { get; set; } = new();

    /// <summary>Counts add up; of the values, the latest counts.</summary>
    public static (Snapshot Progress, Dictionary<string, long> Times) Merge(IEnumerable<DeviceDoc> docs)
    {
        var counts = new Dictionary<string, long>();
        var values = new Dictionary<string, Stamped>();
        foreach (var doc in docs)
        {
            foreach (var (key, n) in doc.Counts) if (!Haraka.Progress.TooOld(key)) counts[key] = counts.GetValueOrDefault(key) + n;
            foreach (var (key, v) in doc.Values)
                if (!Haraka.Progress.TooOld(key) && (!values.TryGetValue(key, out var best) || Newer(key, v, best))) values[key] = v;
        }
        var progress = new Snapshot { Values = values.ToDictionary(v => v.Key, v => v.Value.V) };
        foreach (var (key, n) in counts)
            if (n > 0) progress.Counts[key] = Haraka.Progress.IsFlag(key) ? 1 : n;
        return (progress, values.ToDictionary(v => v.Key, v => v.Value.T));
    }

    static bool Newer(string key, Stamped a, Stamped b) => a.T != b.T ? a.T > b.T : Haraka.Progress.Compare(key, a.V, b.V) > 0;
}

/// <summary>
/// The files in the cloud folder: compressed, then encrypted with your password (AES-256-GCM, the key made from the
/// password with PBKDF2). Without the password they are noise, to the cloud's owner too.
/// </summary>
internal static class SyncCrypto
{
    const int Iterations = 600_000;
    static readonly byte[] Magic = "HARAKA1\n"u8.ToArray();
    const int SaltSize = 16, NonceSize = 12, TagSize = 16;

    /// <summary>The slow part (on purpose: it makes guessing passwords slow). Done once per file's salt.</summary>
    static readonly Dictionary<string, byte[]> Keys = new();

    static byte[] Key(string password, byte[] salt)
    {
        string id = Convert.ToBase64String(SHA256.HashData([.. salt, .. Encoding.UTF8.GetBytes(password)]));
        lock (Keys)
        {
            if (!Keys.TryGetValue(id, out var key))
                Keys[id] = key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
            return key;
        }
    }

    public static byte[] NewSalt() => RandomNumberGenerator.GetBytes(SaltSize);

    public static byte[] Seal(DeviceDoc doc, string password, byte[] salt)
    {
        using var packed = new MemoryStream();
        using (var zip = new GZipStream(packed, CompressionLevel.Optimal)) JsonSerializer.Serialize(zip, doc);
        byte[] plain = packed.ToArray(), nonce = RandomNumberGenerator.GetBytes(NonceSize), tag = new byte[TagSize], data = new byte[plain.Length];
        using var aes = new AesGcm(Key(password, salt), TagSize);
        aes.Encrypt(nonce, plain, data, tag, Magic);
        return [.. Magic, .. salt, .. nonce, .. tag, .. data];
    }

    /// <summary>Null if this isn't a (whole) Haraka file.</summary>
    /// <exception cref="AuthenticationTagMismatchException">Another password.</exception>
    public static DeviceDoc? Open(byte[] file, string password)
    {
        int head = Magic.Length + SaltSize + NonceSize + TagSize;
        if (file.Length <= head || !file.AsSpan(0, Magic.Length).SequenceEqual(Magic)) return null;
        var salt = file[Magic.Length..(Magic.Length + SaltSize)];
        var nonce = file.AsSpan(Magic.Length + SaltSize, NonceSize);
        var tag = file.AsSpan(head - TagSize, TagSize);
        var plain = new byte[file.Length - head];
        using (var aes = new AesGcm(Key(password, salt), TagSize)) aes.Decrypt(nonce, file.AsSpan(head), tag, plain, Magic);
        using var zip = new GZipStream(new MemoryStream(plain), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<DeviceDoc>(zip);
    }

    /// <summary>The password as this PC keeps it: only your Windows account can read it back.</summary>
    public static string Protect(string password) =>
        password.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));

    public static string Unprotect(string stored)
    {
        if (stored.Length == 0) return "";
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser)); }
        catch (Exception e) when (e is CryptographicException or FormatException) { return ""; }   // settings copied from another PC: ask again
    }
}
