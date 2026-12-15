using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace MEDORA.Core.Security;

/// <summary>
/// Dosya/görsel şifreleme: AES-256-GCM, her dosya için benzersiz 12 bayt nonce, 16 bayt doğrulama etiketi.
/// Biçim: "MDRENC01"(8) | keyIdLen(1) | keyId | nonce(12) | tag(16) | ciphertext
/// Ana anahtar MEDORA veri klasöründe saklanır; Windows'ta DPAPI (LocalMachine kapsamı + ek entropi) ile korunur.
/// </summary>
public sealed class FileCrypto
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("MDRENC01");
    private readonly byte[] _key;
    private readonly Dictionary<string, byte[]> _older = new();
    public string KeyId { get; }
    /// <summary>Yalnız okumak için tutulan eski anahtarlar (kimlik → anahtar). Yeni veri her zaman ana anahtarla şifrelenir.</summary>
    public IReadOnlyCollection<string> OlderKeyIds => _older.Keys;
    public void AddOlderKey(byte[] key) { if (key?.Length == 32) { var id = KeyStore.KeyIdOf(key); if (id != KeyId) _older[id] = key; } }
    public bool CanRead(string keyId) => keyId == KeyId || _older.ContainsKey(keyId);
    /// <summary>Şifreli verinin hangi anahtarla şifrelendiği (başlıktan); biçim dışıysa null.</summary>
    public static string KeyIdOfData(ReadOnlySpan<byte> data)
    {
        if (!IsEncrypted(data)) return null;
        int p = Magic.Length; if (data.Length <= p) return null;
        int len = data[p++]; if (data.Length < p + len) return null;
        return Encoding.ASCII.GetString(data.Slice(p, len));
    }

    public FileCrypto(byte[] key, string keyId)
    {
        if (key == null || key.Length != 32) throw new ArgumentException("AES-256 anahtarı 32 bayt olmalı.");
        _key = key; KeyId = keyId;
    }

    /// <summary>Arama için deterministik anahtarlı özet (HKDF ile türetilmiş ayrı alt anahtar).</summary>
    public byte[] Hmac(string value)
    {
        var sub = HKDF.DeriveKey(HashAlgorithmName.SHA256, _key, 32, info: Encoding.ASCII.GetBytes("MEDORA.field-index"));
        return HMACSHA256.HashData(sub, Encoding.UTF8.GetBytes((value ?? "").Trim().ToUpperInvariant()));
    }

    public byte[] EncryptText(string value, string context) => string.IsNullOrEmpty(value) ? null : Encrypt(Encoding.UTF8.GetBytes(value), Encoding.ASCII.GetBytes(context));
    public string DecryptText(byte[] data, string context) => data == null ? null : Encoding.UTF8.GetString(Decrypt(data, Encoding.ASCII.GetBytes(context)));

    public static bool IsEncrypted(ReadOnlySpan<byte> data) => data.Length > Magic.Length && data[..Magic.Length].SequenceEqual(Magic);

    public byte[] Encrypt(byte[] plain, byte[] associatedData = null)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[plain.Length];
        using (var gcm = new AesGcm(_key, 16)) gcm.Encrypt(nonce, plain, cipher, tag, associatedData);
        var kid = Encoding.ASCII.GetBytes(KeyId);
        using var ms = new MemoryStream(Magic.Length + 1 + kid.Length + 28 + cipher.Length);
        ms.Write(Magic); ms.WriteByte((byte)kid.Length); ms.Write(kid); ms.Write(nonce); ms.Write(tag); ms.Write(cipher);
        return ms.ToArray();
    }

    /// <summary>Yanlış anahtar, bozuk veri veya değiştirilmiş içerik CryptographicException fırlatır.</summary>
    public byte[] Decrypt(byte[] data, byte[] associatedData = null)
    {
        if (!IsEncrypted(data)) throw new CryptographicException("MEDORA şifreli dosya biçimi değil.");
        int p = Magic.Length; int kidLen = data[p++];
        if (data.Length < p + kidLen + 28) throw new CryptographicException("Şifreli dosya eksik/bozuk.");
        var kid = Encoding.ASCII.GetString(data, p, kidLen); p += kidLen;
        var key = kid == KeyId ? _key : _older.TryGetValue(kid, out var old) ? old : throw new CryptographicException($"Dosya farklı bir anahtarla şifrelenmiş ({kid}).");
        var nonce = data.AsSpan(p, 12); p += 12;
        var tag = data.AsSpan(p, 16); p += 16;
        var cipher = data.AsSpan(p);
        var plain = new byte[cipher.Length];
        using var gcm = new AesGcm(key, 16);
        gcm.Decrypt(nonce, cipher, tag, plain, associatedData);
        return plain;
    }
}

/// <summary>Ana anahtarı oluşturur/yükler. Anahtar asla veritabanında veya kaynak kodda tutulmaz.</summary>
public static class KeyStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("MEDORA.KeyStore.v1");

    public static FileCrypto LoadOrCreate(string keyDirectory, string keyName = "master")
    {
        Directory.CreateDirectory(keyDirectory);
        var path = Path.Combine(keyDirectory, keyName + ".key");
        byte[] key;
        if (File.Exists(path))
        {
            key = Unprotect(File.ReadAllBytes(path));
        }
        else
        {
            key = RandomNumberGenerator.GetBytes(32);
            File.WriteAllBytes(path, Protect(key));
            TryRestrict(path);
        }
        var crypto = new FileCrypto(key, KeyIdOf(key));
        // Önceki kurulumlardan taşınan anahtarlar (older-*.key): eski dosyalar okunabilsin diye yalnız çözmede kullanılır.
        foreach (var f in Directory.GetFiles(keyDirectory, "older-*.key"))
            if (TryRead(f, out var k)) crypto.AddOlderKey(k);
        return crypto;
    }

    public static string KeyIdOf(byte[] key) => Convert.ToHexString(SHA256.HashData(key))[..12].ToLowerInvariant();

    /// <summary>Anahtar dosyasını okumayı dener (bu makinede çözülebiliyorsa).</summary>
    public static bool TryRead(string path, out byte[] key)
    {
        key = null;
        try { key = Unprotect(File.ReadAllBytes(path)); return key.Length == 32; } catch { return false; }
    }

    /// <summary>Var olan bir anahtarı bu klasöre (korumalı biçimde) yazar.</summary>
    public static void Write(string path, byte[] key)
    {
        File.WriteAllBytes(path, Protect(key));
        TryRestrict(path);
    }

    /// <summary>Yedek arşivleri için paroladan anahtar türetme (PBKDF2, 200.000 iterasyon).</summary>
    public static FileCrypto FromPassphrase(string passphrase, byte[] salt)
    {
        var key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, 200_000, HashAlgorithmName.SHA256, 32);
        return new FileCrypto(key, "pass-" + Convert.ToHexString(salt)[..8].ToLowerInvariant());
    }

    private static byte[] Protect(byte[] key)
    {
        if (OperatingSystem.IsWindows()) return WinProtect(key);
        return Encoding.ASCII.GetBytes("RAW1").Concat(key).ToArray(); // yalnız Linux test ortamı; dosya izni 600
    }

    private static byte[] Unprotect(byte[] stored)
    {
        if (stored.Length == 36 && Encoding.ASCII.GetString(stored, 0, 4) == "RAW1") return stored[4..];
        if (OperatingSystem.IsWindows()) return WinUnprotect(stored);
        throw new CryptographicException("Anahtar dosyası bu platformda çözülemiyor (DPAPI yalnız Windows).");
    }

    [SupportedOSPlatform("windows")]
    private static byte[] WinProtect(byte[] key) => ProtectedData.Protect(key, Entropy, DataProtectionScope.LocalMachine);
    [SupportedOSPlatform("windows")]
    private static byte[] WinUnprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.LocalMachine);

    private static void TryRestrict(string path)
    {
        try { if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
    }
}
