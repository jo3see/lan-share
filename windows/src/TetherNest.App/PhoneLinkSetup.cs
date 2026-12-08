using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace TetherNest;

internal sealed record SavedPhoneLink(PhoneSettings Hotspot, byte[] Key, byte[] ProtectedIdentity) : IDisposable
{
    public void Dispose() => CryptographicOperations.ZeroMemory(Key);
}

// A completed wizard replaces identity, hotspot profile and key in one atomic file.
// Earlier versions' files are read when there is no combined record.
internal sealed class PhoneLinkStore(string directory)
{
    internal static PhoneLinkStore Current { get; } = new(PhoneSettings.DirectoryPath);
    private string PathName => Path.Combine(directory, "linked-phone.dpapi");
    internal bool Exists => File.Exists(PathName);

    internal SavedPhoneLink? Read()
    {
        if (!Exists)
            return null;
        byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(PathName), null, DataProtectionScope.CurrentUser);
        try
        {
            var state = JsonSerializer.Deserialize<SavedPhoneLink>(clear);
            if (state is { Hotspot: not null, Key.Length: 16, ProtectedIdentity.Length: > 0 })
                return state;
            state?.Dispose();
            throw new InvalidOperationException("The saved iPhone setup could not be read.");
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }

    internal void Write(PhoneSettings hotspot, byte[] key, byte[] protectedIdentity)
    {
        if (key.Length != 16 || protectedIdentity.Length == 0 || string.IsNullOrWhiteSpace(hotspot.Profile))
            throw new InvalidOperationException("The new iPhone setup is incomplete.");
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, $"linked-phone-{Guid.NewGuid():N}.tmp");
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(new SavedPhoneLink(hotspot, key, protectedIdentity));
        try
        {
            byte[] encrypted = ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser);
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(encrypted);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, PathName, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }
}

internal sealed class PhoneLinkDraft(
    bool replacing,
    Func<byte[], Action<string>, CancellationToken, Task<string>> verify,
    Action<PhoneSettings, byte[], string> commit) : IDisposable
{
    private bool confirmed = !replacing;
    private byte[]? verifiedKey;
    private string? identity;

    internal void ConfirmReplacement() => confirmed = true;

    internal async Task VerifyAsync(byte[] key, Action<string> report, CancellationToken token)
    {
        if (!confirmed)
            throw new InvalidOperationException("Confirm the current iPhone setup before proceeding.");
        ClearVerification();
        string result = await verify(key, report, token);
        token.ThrowIfCancellationRequested();
        verifiedKey = key.ToArray();
        identity = result;
    }

    internal void Complete(PhoneSettings hotspot)
    {
        if (!confirmed || verifiedKey == null || string.IsNullOrEmpty(identity))
            throw new InvalidOperationException("Verify the iPhone over Bluetooth before saving its hotspot.");
        commit(hotspot, verifiedKey, identity);
        ClearVerification();
    }

    private void ClearVerification()
    {
        if (verifiedKey != null)
            CryptographicOperations.ZeroMemory(verifiedKey);
        verifiedKey = null;
        identity = null;
    }

    public void Dispose() => ClearVerification();
}

internal static class FirstRunSetup
{
    private static string SeenPath => Path.Combine(PhoneSettings.DirectoryPath, "onboarding-seen");
    internal static bool ShouldOffer(bool seen, bool hotspotSaved, bool keySaved, bool linkSaved) =>
        !seen && !hotspotSaved && !keySaved && !linkSaved;

    internal static bool ShouldOffer() => ShouldOffer(File.Exists(SeenPath),
        PhoneSettings.Load() != null, CompanionSettings.HasKey, DirectPhoneLink.IsSaved);

    internal static void MarkSeen()
    {
        Directory.CreateDirectory(PhoneSettings.DirectoryPath);
        File.WriteAllText(SeenPath, "shown");
    }
}

internal static class SignInStartup
{
    internal const string RunSubkey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ValueName = "TetherNest";

    internal static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunSubkey);
        return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
    }

    internal static void Apply(bool original, bool enabled, string executable, Action<string?> write)
    {
        if (original == enabled)
            return;
        string? command = enabled ? $"\"{executable}\"" : null;
        if (command?.Length > 260)
            throw new InvalidOperationException("The program path is too long for Windows sign-in startup.");
        write(command);
    }

    internal static void Save(bool original, bool enabled) =>
        Apply(original, enabled, Application.ExecutablePath, command =>
        {
            if (command == null)
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunSubkey, writable: true);
                key?.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            else
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunSubkey);
                key.SetValue(ValueName, command, RegistryValueKind.String);
            }
        });
}