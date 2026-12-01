using System.Security.Cryptography;
using System.Text;

namespace WEBVisualTime.Servicios.Autenticacion;

public sealed class MembershipPasswordVerifier
{
    private readonly byte[]? decryptionKey;

    public MembershipPasswordVerifier(string? hexKey)
    {
        if (string.IsNullOrWhiteSpace(hexKey))
            return;

        hexKey = hexKey.Trim();
        if (hexKey.Length is not (32 or 48 or 64) || !hexKey.All(Uri.IsHexDigit))
            throw new InvalidOperationException("FrontOfficeAuth:DecryptionKey debe ser una clave AES hexadecimal válida.");

        decryptionKey = Convert.FromHexString(hexKey);
    }

    public bool IsConfigured => decryptionKey is not null;

    public bool Verify(string password, string? storedPassword)
    {
        if (decryptionKey is null || string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(storedPassword))
            return false;

        Span<byte> stored = stackalloc byte[192];
        if (!Convert.TryFromBase64String(storedPassword, stored, out var storedLength) ||
            storedLength == 0 || storedLength % 16 != 0)
            return false;

        // Membership uses UTF-16LE with AES-CBC, a zero IV and PKCS#7 padding.
        // Compare the encrypted bytes so the stored password is never decrypted.
        var passwordBytes = Encoding.Unicode.GetBytes(password);
        try
        {
            using var aes = Aes.Create();
            aes.Key = decryptionKey;
            Span<byte> iv = stackalloc byte[16];
            iv.Clear();
            var candidate = aes.EncryptCbc(passwordBytes, iv, PaddingMode.PKCS7);
            return CryptographicOperations.FixedTimeEquals(candidate, stored[..storedLength]);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }
}
