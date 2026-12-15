using System.Security.Cryptography;
using System.Text;

namespace MEDORA.Core.Security;

/// <summary>
/// PBKDF2-HMAC-SHA256 parola özeti. Her hesap için 16 bayt kriptografik rastgele tuz,
/// 32 bayt özet ve iterasyon sayısı birlikte saklanır. Doğrulama sabit zamanlıdır.
/// </summary>
public static class PasswordHasher
{
    public const int DefaultIterations = 600_000;
    public const int MinIterations = 10_000;
    public const int MaxIterations = 5_000_000;
    public const string Algorithm = "PBKDF2-SHA256";

    public sealed record HashResult(byte[] Hash, byte[] Salt, int Iterations);

    public static HashResult Hash(string password, int iterations = DefaultIterations)
    {
        if (string.IsNullOrEmpty(password)) throw new ArgumentException("Parola boş olamaz.", nameof(password));
        if (iterations < MinIterations || iterations > MaxIterations) throw new ArgumentOutOfRangeException(nameof(iterations));
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);
        return new HashResult(hash, salt, iterations);
    }

    public static bool Verify(string password, byte[] hash, byte[] salt, int iterations)
    {
        if (password == null || hash == null || salt == null) return false;
        if (iterations < MinIterations || iterations > MaxIterations || hash.Length != 32 || salt.Length < 16) return false;
        var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(actual, hash);
    }

    /// <summary>Kullanıcı yokken de aynı süreyi harcamak için (kullanıcı adı keşfini zorlaştırır).</summary>
    public static void DummyVerify(string password)
    {
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password ?? string.Empty), DummySalt, DefaultIterations, HashAlgorithmName.SHA256, 32);
    }
    private static readonly byte[] DummySalt = RandomNumberGenerator.GetBytes(16);

    /// <summary>Tek kullanımlık kodlar için SHA-256 (kod zaten yüksek entropili ve kısa ömürlüdür).</summary>
    public static byte[] Sha256(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty));
}

public static class PasswordGenerator
{
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";
    private const string Digits = "23456789";
    private const string Symbols = "!@#$%*?+";

    /// <summary>Politikaya uyan, okunması kolay (karışan karakterler çıkarılmış) geçici parola.</summary>
    public static string Temporary(int length = 12)
    {
        if (length < 10) length = 10;
        var chars = new List<char>
        {
            Upper[RandomNumberGenerator.GetInt32(Upper.Length)],
            Lower[RandomNumberGenerator.GetInt32(Lower.Length)],
            Digits[RandomNumberGenerator.GetInt32(Digits.Length)],
            Symbols[RandomNumberGenerator.GetInt32(Symbols.Length)]
        };
        var all = Upper + Lower + Digits;
        while (chars.Count < length) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);
        for (int i = chars.Count - 1; i > 0; i--) { int j = RandomNumberGenerator.GetInt32(i + 1); (chars[i], chars[j]) = (chars[j], chars[i]); }
        return new string(chars.ToArray());
    }

    /// <summary>Kurtarma kodu: 4-4-4 biçiminde 12 karakter (yaklaşık 60 bit).</summary>
    public static string RecoveryCode()
    {
        const string a = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var c = new char[12];
        for (int i = 0; i < c.Length; i++) c[i] = a[RandomNumberGenerator.GetInt32(a.Length)];
        var s = new string(c);
        return $"{s[..4]}-{s[4..8]}-{s[8..]}";
    }
}

public static class PasswordPolicy
{
    public const int MinLength = 10;

    /// <summary>Politika ihlallerini yerelleştirme anahtarları olarak döndürür; boş liste = geçerli.</summary>
    public static IReadOnlyList<string> Validate(string password, string username = null, string email = null)
    {
        var errors = new List<string>();
        if (string.IsNullOrEmpty(password)) { errors.Add("pw.required"); return errors; }
        if (password.Length < MinLength) errors.Add("pw.length");
        if (password.Length > 128) errors.Add("pw.toolong");
        if (!password.Any(char.IsUpper)) errors.Add("pw.upper");
        if (!password.Any(char.IsLower)) errors.Add("pw.lower");
        if (!password.Any(char.IsDigit)) errors.Add("pw.digit");
        if (password.All(char.IsLetterOrDigit)) errors.Add("pw.symbol");
        if (!string.IsNullOrEmpty(username) && password.Contains(username, StringComparison.OrdinalIgnoreCase)) errors.Add("pw.username");
        if (!string.IsNullOrEmpty(email))
        {
            var local = email.Split('@')[0];
            if (local.Length >= 4 && password.Contains(local, StringComparison.OrdinalIgnoreCase)) errors.Add("pw.username");
        }
        return errors.Distinct().ToList();
    }
}
