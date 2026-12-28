
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using QRCoder;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Services;

/// <summary>
/// Usługa obsługująca TOTP (jednorazowe hasło oparte na czasie), używane m.in. przez Google Authenticator.
/// Generuje sekrety, weryfikuje kody i obsługuje kody zapasowe.
/// Implementacja zgodna z RFC 6238, wykorzystująca HMAC-SHA1.
/// </summary>
public sealed class TwoFactorService : ITwoFactorService
{
    private readonly TwoFactorSettings _settings;
    private const int SecretKeySize = 20; // 160 bitów dla TOTP
    private const int CodeLength = 6;
    private const long TimeStep = 30; // 30 sekund zgodnie z RFC 6238

    public TwoFactorService(IOptions<TwoFactorSettings> options)
    {
        _settings = options.Value ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// Generuje nowy sekret TOTP dla administratora.
    /// Zwraca kod QR jako adres URL danych oraz klucz w formacie Base32 do ręcznego wpisania.
    /// </summary>
    public TwoFactorSecretDto GenerateSecret()
    {
        try
        {
            // Generuje losowy sekret o długości 20 bajtów (160 bitów).
            byte[] secret = new byte[SecretKeySize];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(secret);
            }

            var secretBase32 = Base32Encode(secret);

            // Tworzy adres URL kodu QR w formacie otpauth:// dla Google Authenticator.
            var issuer = _settings.Issuer;
            var qrUrl = $"otpauth://totp/{issuer}?secret={secretBase32}&issuer={issuer}";

            // Tworzy kod QR jako obraz PNG i koduje go w adresie URL danych Base64.
            var qrCodeGenerator = new QRCodeGenerator();
            var qrCodeData = qrCodeGenerator.CreateQrCode(qrUrl, QRCodeGenerator.ECCLevel.Q);
            var qrCode = new PngByteQRCode(qrCodeData);
            var qrCodePng = qrCode.GetGraphic(_settings.QrCodeSize);
            var qrCodeDataUrl = $"data:image/png;base64,{Convert.ToBase64String(qrCodePng)}";

            return new TwoFactorSecretDto
            {
                Secret = secretBase32,
                QrCodeDataUrl = qrCodeDataUrl
            };
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Failed to generate TOTP secret", ex);
        }
    }

    /// <summary>
    /// Weryfikuje sześciocyfrowy kod TOTP z aplikacji uwierzytelniającej.
    /// Dopuszcza bieżące okno czasowe oraz po jednym sąsiednim oknie z każdej strony.
    /// Implementacja zgodna z RFC 6238.
    /// </summary>
    public bool VerifyCode(string secret, string code)
    {
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(code))
            return false;

        try
        {
            // 6 Digits 
            if (!code.All(char.IsDigit) || code.Length != CodeLength)
                return false;

            byte[] secretBytes = Base32Decode(secret);

            // Timestep 30 sekund
            long currentTimeCounter = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / TimeStep; 

            // Check 3 time windows - tolerance
            for (int i = -1; i <= 1; i++)
            {
                long timeCounter = currentTimeCounter + i;
                string totp = GenerateTotp(secretBytes, timeCounter);
                
                if (totp == code)
                    return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Generuje kod TOTP dla podanego licznika czasu.
    /// Implementacja RFC 6238 wykorzystująca HMAC-SHA1.
    /// </summary>
    private string GenerateTotp(byte[] secret, long timeCounter)
    {
        byte[] timeCounterBytes = BitConverter.GetBytes(timeCounter);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(timeCounterBytes);

        using (var hmac = new HMACSHA1(secret))
        {
            byte[] hash = hmac.ComputeHash(timeCounterBytes);
            
            // Stosuje dynamiczne skrócenie: wybiera czterobajtowy fragment skrótu na podstawie przesunięcia.
            int offset = hash[^1] & 0xf; // Cztery najmłodsze bity ostatniego bajtu wyznaczają przesunięcie.
            int code = ((hash[offset] & 0x7f) << 24)
                     | ((hash[offset + 1] & 0xff) << 16)
                     | ((hash[offset + 2] & 0xff) << 8)
                     | (hash[offset + 3] & 0xff);

            // Zwraca kod składający się z sześciu cyfr.
            return (code % 1000000).ToString("D6");
        }
    }

    /// <summary>
    /// Koduje tablicę bajtów do ciągu znaków Base32 (RFC 4648).
    /// </summary>
    private string Base32Encode(byte[] input)
    {
        if (input == null || input.Length == 0)
            return string.Empty;

        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var sb = new StringBuilder();
        int bits = 0;
        int value = 0;

        foreach (byte b in input)
        {
            value = (value << 8) | b;
            bits += 8;

            while (bits >= 5)
            {
                bits -= 5;
                sb.Append(alphabet[(value >> bits) & 31]);
            }
        }

        if (bits > 0)
            sb.Append(alphabet[(value << (5 - bits)) & 31]);

        // Uzupełnia wynik znakami dopełnienia.
        while (sb.Length % 8 != 0)
            sb.Append('=');

        return sb.ToString();
    }

    /// <summary>
    /// Dekoduje ciąg znaków Base32 do tablicy bajtów (RFC 4648).
    /// </summary>
    private byte[] Base32Decode(string input)
    {
        if (string.IsNullOrEmpty(input))
            return Array.Empty<byte>();

        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        input = input.TrimEnd('=').ToUpper();

        var output = new List<byte>();
        int bits = 0;
        int value = 0;

        foreach (char c in input)
        {
            int charValue = alphabet.IndexOf(c);
            if (charValue < 0)
                throw new FormatException($"Invalid Base32 character: {c}");

            value = (value << 5) | charValue;
            bits += 5;

            if (bits >= 8)
            {
                bits -= 8;
                output.Add((byte)((value >> bits) & 255));
            }
        }

        return output.ToArray();
    }

    /// <summary>
    /// Generuje kody zapasowe.
    /// Zwraca je w postaci jawnej; przed zapisaniem należy je zahaszować.
    /// </summary>
    public string[] GenerateBackupCodes()
    {
        var codes = new string[_settings.BackupCodeCount];
        
        using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
        {
            for (int i = 0; i < _settings.BackupCodeCount; i++)
            {
                // Generuje sześć losowych bajtów, które posłużą do utworzenia kodu alfanumerycznego.
                byte[] randomBytes = new byte[6];
                rng.GetBytes(randomBytes);
                
                // Tworzy kod alfanumeryczny, pomijając znaki łatwe do pomylenia: I, O, L i 0.
                const string validChars = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
                var sb = new StringBuilder(8);
                
                for (int j = 0; j < 8; j++)
                {
                    sb.Append(validChars[randomBytes[j % randomBytes.Length] % validChars.Length]);
                }
                
                codes[i] = sb.ToString();
            }
        }
        
        return codes;
    }

    /// <summary>
    /// Haszuje kod zapasowy algorytmem SHA-256 przed zapisaniem w bazie danych.
    /// </summary>
    public string HashBackupCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentNullException(nameof(code));

        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            var normalizedCode = code.Trim().ToUpperInvariant();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(normalizedCode));
            return Convert.ToBase64String(hash);
        }
    }

    /// <summary>
    /// Weryfikuje kod zapasowy na podstawie zapisanych skrótów.
    /// Zwraca informację o poprawności oraz indeks dopasowanego skrótu, aby można było usunąć wykorzystany kod.
    /// </summary>
    public (bool IsValid, int? MatchedIndex) VerifyBackupCode(string code, string[] hashedCodes)
    {
        if (string.IsNullOrWhiteSpace(code) || hashedCodes == null || hashedCodes.Length == 0)
            return (false, null);

        try
        {
            string codeHash = HashBackupCode(code);
            
            for (int i = 0; i < hashedCodes.Length; i++)
            {
                // Porównuje wartości w stałym czasie, aby ograniczyć ryzyko ataków czasowych.
                if (ConstantTimeEquals(codeHash, hashedCodes[i]))
                {
                    return (true, i);
                }
            }
            
            return (false, null);
        }
        catch
        {
            return (false, null);
        }
    }

    /// <summary>
    /// Porównuje ciągi znaków w stałym czasie, aby ograniczyć ryzyko ataków czasowych.
    /// </summary>
    private static bool ConstantTimeEquals(string a, string b)
    {
        if (a == null && b == null) return true;
        if (a == null || b == null) return false;
        
        int result = a.Length ^ b.Length;
        for (int i = 0; i < a.Length && i < b.Length; i++)
        {
            result |= a[i] ^ b[i];
        }
        return result == 0;
    }
}
