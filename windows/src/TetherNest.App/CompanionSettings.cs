using System.Security.Cryptography;
using System.Text.Json;
namespace TetherNest;
public sealed record CompanionSettings(bool WakeEnabled,WifiProfile[] Preferred)
{
    private static string PathName=>Path.Combine(PhoneSettings.DirectoryPath,"companion.json");
    internal static string KeyPath=>Path.Combine(PhoneSettings.DirectoryPath,"companion-key.dpapi");
    public static CompanionSettings Load()=>File.Exists(PathName)?JsonSerializer.Deserialize<CompanionSettings>(File.ReadAllText(PathName))??new(false,[]):new(false,[]);
    public void Save(){Directory.CreateDirectory(PhoneSettings.DirectoryPath);File.WriteAllText(PathName,JsonSerializer.Serialize(this));}
    internal static bool HasKey => PhoneLinkStore.Current.Exists || File.Exists(KeyPath);

    public static byte[] LoadKey()
    {
        using var combined = PhoneLinkStore.Current.Read();
        return combined != null ? combined.Key.ToArray() :
            ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), null, DataProtectionScope.CurrentUser);
    }

    public static void SaveKey(byte[] key)
    {
        if (key.Length != 16)
            throw new ArgumentException("Use the 32-character pairing code.");
        using var combined = PhoneLinkStore.Current.Read();
        if (combined != null)
        {
            PhoneLinkStore.Current.Write(combined.Hotspot, key, combined.ProtectedIdentity);
            return;
        }
        Directory.CreateDirectory(PhoneSettings.DirectoryPath);
        var encrypted = ProtectedData.Protect(key, null, DataProtectionScope.CurrentUser);
        string temp = KeyPath + ".tmp";
        File.WriteAllBytes(temp, encrypted);
        File.Move(temp, KeyPath, overwrite: true);
    }

    internal static void SavePairingCode(string input)
    {
        byte[] bytes = ParsePairingCode(input);
        try { SaveKey(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal static byte[] ParsePairingCode(string input)
    {
        string value = input.Trim();
        if (value.Length != 32 || !value.All(char.IsAsciiHexDigit))
            throw new InvalidOperationException("Enter exactly 32 hexadecimal characters.");
        return Convert.FromHexString(value);
    }
}
