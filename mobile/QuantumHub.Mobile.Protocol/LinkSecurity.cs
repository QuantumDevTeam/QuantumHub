using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace QuantumHub.Mobile.Protocol;

/// <summary>
/// Сопряжение без ввода паролей. Хаб показывает сертификат TLS, обе стороны обмениваются случайными числами,
/// причём телефон сначала обещает своё (<see cref="Commit"/>), и только потом раскрывает. Из отпечатка сертификата,
/// который видит телефон, и обоих чисел обе стороны считают шестизначный код. Если между ними кто-то стоит,
/// телефон видит его сертификат, и коды не совпадут; подогнать их он не может, потому что не знает число телефона,
/// когда выбирает своё.
/// </summary>
public static class LinkSecurity
{
    /// <summary>Версия протокола связи.</summary>
    public const uint Protocol = 1;

    /// <summary>Длина случайных чисел и секретов.</summary>
    public const int SecretSize = 32;

    /// <summary>Отпечаток сертификата: SHA-256 от DER.</summary>
    /// <param name="certificate">Сертификат.</param>
    public static byte[] Fingerprint(X509Certificate certificate) => SHA256.HashData(certificate.GetRawCertData());

    /// <summary>Отпечаток для людей: первые байты в hex через двоеточие.</summary>
    /// <param name="fingerprint">Отпечаток.</param>
    public static string Pretty(ReadOnlySpan<byte> fingerprint) =>
        string.Join(':', fingerprint[..Math.Min(8, fingerprint.Length)].ToArray().Select(b => b.ToString("X2")));

    /// <summary>Новое случайное число или секрет.</summary>
    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(SecretSize);

    /// <summary>Обещание числа: по нему число не узнать, но и подменить потом нельзя.</summary>
    /// <param name="nonce">Число.</param>
    public static byte[] Commit(ReadOnlySpan<byte> nonce) => Hash("qh-mobile-commit", nonce);

    /// <summary>Совпадает ли раскрытое число с обещанием.</summary>
    /// <param name="commitment">Обещание.</param>
    /// <param name="nonce">Раскрытое число.</param>
    public static bool Verify(ReadOnlySpan<byte> commitment, ReadOnlySpan<byte> nonce) =>
        CryptographicOperations.FixedTimeEquals(commitment, Commit(nonce));

    /// <summary>Код сверки: шесть цифр через пробел, например «042 917».</summary>
    /// <param name="hubFingerprint">Отпечаток сертификата хаба, каким его видит эта сторона.</param>
    /// <param name="deviceId">Id телефона.</param>
    /// <param name="hubNonce">Число хаба.</param>
    /// <param name="phoneNonce">Число телефона.</param>
    public static string Sas(ReadOnlySpan<byte> hubFingerprint, string deviceId, ReadOnlySpan<byte> hubNonce, ReadOnlySpan<byte> phoneNonce)
    {
        var id = Encoding.UTF8.GetBytes(deviceId);
        var input = new byte[hubFingerprint.Length + id.Length + hubNonce.Length + phoneNonce.Length];
        var span = input.AsSpan();
        hubFingerprint.CopyTo(span);
        id.CopyTo(span[hubFingerprint.Length..]);
        hubNonce.CopyTo(span[(hubFingerprint.Length + id.Length)..]);
        phoneNonce.CopyTo(span[(hubFingerprint.Length + id.Length + hubNonce.Length)..]);

        var value = BinaryPrimitives.ReadUInt32BigEndian(Hash("qh-mobile-sas", input)) % 1_000_000;
        var digits = value.ToString("D6");
        return $"{digits[..3]} {digits[3..]}";
    }

    /// <summary>Что хаб хранит вместо секрета телефона.</summary>
    /// <param name="token">Секрет.</param>
    public static byte[] HashToken(ReadOnlySpan<byte> token) => Hash("qh-mobile-token", token);

    /// <summary>Сверяет секрет с сохранённым хешем за постоянное время.</summary>
    /// <param name="token">Секрет от телефона.</param>
    /// <param name="hash">Сохранённый хеш.</param>
    public static bool CheckToken(ReadOnlySpan<byte> token, ReadOnlySpan<byte> hash) =>
        token.Length == SecretSize && CryptographicOperations.FixedTimeEquals(HashToken(token), hash);

    /// <summary>Самоподписанный сертификат хаба: ECDSA P-256, на 20 лет. Доверие к нему даёт сопряжение, а не цепочка.</summary>
    /// <param name="name">Имя в сертификате.</param>
    /// <returns>Сертификат с закрытым ключом в PFX без пароля.</returns>
    public static byte[] CreateCertificate(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={Sanitize(name)}, O=QuantumHub Mobile", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var now = DateTimeOffset.UtcNow;
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(20));
        return certificate.Export(X509ContentType.Pfx);
    }

    private static string Sanitize(string name)
    {
        var clean = new string(name.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.').ToArray()).Trim();
        return clean.Length == 0 ? "QuantumHub" : clean;
    }

    private static byte[] Hash(string label, ReadOnlySpan<byte> data)
    {
        var prefix = Encoding.ASCII.GetBytes(label);
        var input = new byte[prefix.Length + 1 + data.Length];
        prefix.CopyTo(input, 0);
        data.CopyTo(input.AsSpan(prefix.Length + 1));
        return SHA256.HashData(input);
    }
}
