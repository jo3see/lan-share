using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using TetherNest.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace TetherNest;

internal static class DirectPhoneLink
{
    private static readonly string LinkPath = Path.Combine(PhoneSettings.DirectoryPath, "companion-link.dpapi");
    private static readonly string MigrationPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TetherNestLinkTest", "device-id.txt");

    internal static bool IsSaved => PhoneLinkStore.Current.Exists || File.Exists(LinkPath);
    internal static bool HasTestIdentity => File.Exists(MigrationPath);

    internal static string? Load(byte[] key)
    {
        if (!IsSaved)
            return null;
        byte[]? clear = null;
        try
        {
            using var combined = PhoneLinkStore.Current.Read();
            var protectedIdentity = combined?.ProtectedIdentity ?? File.ReadAllBytes(LinkPath);
            clear = ProtectedData.Unprotect(protectedIdentity, key, DataProtectionScope.CurrentUser);
            return ValidateIdentity(Encoding.UTF8.GetString(clear));
        }
        catch (CryptographicException e)
        {
            throw new InvalidOperationException(
                "The saved iPhone link cannot be read with this pairing key. Select Settings → Advanced → Bluetooth troubleshooting, then Verify iPhone link.", e);
        }
        finally
        {
            if (clear != null)
                CryptographicOperations.ZeroMemory(clear);
        }
    }

    internal static async Task VerifyAndSaveAsync(bool discover, Action<string> progress, CancellationToken token)
    {
        byte[] key = CompanionSettings.LoadKey();
        try
        {
            string? candidate = discover ? null : await ReadCandidateAsync(key, token);
            string verifiedIdentity = await VerifyIdentityAsync(candidate, key, progress, token);
            token.ThrowIfCancellationRequested();
            Save(verifiedIdentity, key);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    internal static Task<string> VerifyNewIdentityAsync(byte[] key, Action<string> progress, CancellationToken token) =>
        VerifyIdentityAsync(null, key, progress, token);

    internal static void CommitNewSetup(PhoneSettings hotspot, byte[] key, string identity) =>
        PhoneLinkStore.Current.Write(hotspot, key, ProtectIdentity(identity, key));

    private static Task<string> VerifyIdentityAsync(string? candidate, byte[] key, Action<string> progress, CancellationToken token) =>
        VerifyWithDiscoveryFallbackAsync(candidate, async (identity, ct) =>
        {
            using var session = new DirectGattSession();
            if (identity == null)
                await session.FindAsync(ct);
            else
                await session.OpenAsync(identity, ct);
            progress("Verifying your iPhone link…");
            await session.DiscoverCharacteristicsAsync(ct);
            await DirectBleExchange.Exchange(key, verifyOnly: true, session.WriteAsync, session.ReadAsync, ct);
            return session.DeviceId;
        }, progress, token);

    private static async Task<string?> ReadCandidateAsync(byte[] key, CancellationToken token)
    {
        try
        {
            if (Load(key) is { } saved)
                return saved;
        }
        catch (InvalidOperationException)
        {
            // A stale or unreadable saved link can be replaced only after new authentication.
        }

        if (!HasTestIdentity)
            return null;
        try
        {
            return ValidateIdentity(await File.ReadAllTextAsync(MigrationPath, token));
        }
        catch (Exception e) when (e is InvalidOperationException or FileNotFoundException)
        {
            return null;
        }
    }

    internal static async Task<string> VerifyWithDiscoveryFallbackAsync(
        string? candidate, Func<string?, CancellationToken, Task<string>> verify,
        Action<string> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (candidate != null)
        {
            progress("Checking the saved iPhone link…");
            using var savedDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            savedDeadline.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                return await verify(candidate, savedDeadline.Token);
            }
            catch (DirectGattUnavailableException) when (!token.IsCancellationRequested) { }
            catch (OperationCanceledException) when (savedDeadline.IsCancellationRequested && !token.IsCancellationRequested) { }
        }

        token.ThrowIfCancellationRequested();
        progress(HotspotFeedback.LookingForPhone);
        using var discoveryDeadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        discoveryDeadline.CancelAfter(TimeSpan.FromSeconds(20));
        return await verify(null, discoveryDeadline.Token);
    }

    private static string ValidateIdentity(string value)
    {
        string identity = value.Trim();
        if (identity.Length is 0 or > 4096 || identity.Any(char.IsControl))
            throw new InvalidOperationException("The saved iPhone identity is invalid. Select Settings → Advanced → Bluetooth troubleshooting, then Find iPhone for setup.");
        return identity;
    }

    private static void Save(string identity, byte[] key)
    {
        byte[] encrypted = ProtectIdentity(identity, key);
        using var combined = PhoneLinkStore.Current.Read();
        if (combined != null)
        {
            PhoneLinkStore.Current.Write(combined.Hotspot, key, encrypted);
            return;
        }
        Directory.CreateDirectory(PhoneSettings.DirectoryPath);
        string temp = LinkPath + ".tmp";
        File.WriteAllBytes(temp, encrypted);
        File.Move(temp, LinkPath, overwrite: true);
    }

    private static byte[] ProtectIdentity(string identity, byte[] key)
    {
        var clear = Encoding.UTF8.GetBytes(ValidateIdentity(identity));
        try { return ProtectedData.Protect(clear, key, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
}

internal sealed class DirectGattUnavailableException(string message, Exception? inner = null)
    : InvalidOperationException(message, inner);

internal sealed class DirectGattSession : IDisposable
{
    private static readonly Guid ServiceId = new("F2AF0D0A-3A98-4DE4-B108-024EBDD72476");
    private static readonly Guid RequestId = new("E0ED6277-4C9B-481D-90A9-D9C6373392E4");
    private static readonly Guid ReceiptId = new("5DF79C78-F8F0-40AE-807E-E1A0AB09B1AE");
    private BluetoothLEDevice? phone;
    private GattSession? maintainedSession;
    private GattDeviceService? service;
    private GattCharacteristic? request, receipt;

    internal string DeviceId => phone!.DeviceId;

    internal async Task OpenAsync(string identity, CancellationToken token)
    {
        try
        {
            phone = await BluetoothLEDevice.FromIdAsync(identity).AsTask(token);
        }
        catch (Exception e) when (e is ArgumentException ||
            e is COMException && e.HResult != unchecked((int)0x80070005))
        {
            throw new DirectGattUnavailableException($"Windows could not open the saved Bluetooth identity (0x{e.HResult:X8}).", e);
        }

        catch (Exception e) when (e is UnauthorizedAccessException or COMException)
        {
            throw new InvalidOperationException($"Windows denied access to the saved iPhone link (0x{e.HResult:X8}).", e);
        }

        if (phone == null)
            throw new DirectGattUnavailableException("Windows couldn't reach the saved iPhone link.");
    }

    internal async Task FindAsync(CancellationToken token)
    {
        var found = new TaskCompletionSource<(ulong Address, BluetoothAddressType Type)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.AdvertisementFilter.Advertisement.ServiceUuids.Add(ServiceId);
        watcher.Received += (_, e) =>
        {
            if (e.Advertisement.ServiceUuids.Contains(ServiceId))
                found.TrySetResult((e.BluetoothAddress, e.BluetoothAddressType));
        };
        watcher.Stopped += (_, e) => found.TrySetException(
            new InvalidOperationException($"Bluetooth scanning stopped: {e.Error}."));
        watcher.Start();
        try
        {
            var match = await found.Task.WaitAsync(TimeSpan.FromSeconds(12), token);
            await OpenDiscoveredDeviceAsync(match.Address, match.Type, token);
        }
        catch (TimeoutException e)
        {
            throw new DirectGattUnavailableException(HotspotFeedback.PhoneNotFound, e);
        }
        finally
        {
            watcher.Stop();
        }
    }

    internal async Task OpenDiscoveredDeviceAsync(ulong address, BluetoothAddressType addressType, CancellationToken token)
    {
        phone = await BluetoothLEDevice.FromBluetoothAddressAsync(address, addressType).AsTask(token);
        if (phone == null)
            throw new DirectGattUnavailableException("Windows found the iPhone but couldn’t connect. Keep it nearby and try again.");
    }

    internal async Task MaintainConnectionAsync(Action<string> report, CancellationToken token)
    {
        maintainedSession = await GattSession.FromDeviceIdAsync(phone!.BluetoothDeviceId).AsTask(token);
        if (maintainedSession == null || !maintainedSession.CanMaintainConnection)
        {
            report("Windows cannot maintain this iPhone GATT session; continuing discovery.");
            return;
        }

        var session = maintainedSession;
        var active = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void StatusChanged(GattSession sender, GattSessionStatusChangedEventArgs args)
        {
            if (args.Status == GattSessionStatus.Active)
                active.TrySetResult();
        }

        session.SessionStatusChanged += StatusChanged;
        try
        {
            report("Waiting for Windows to establish the iPhone GATT session.");
            session.MaintainConnection = true;
            if (session.SessionStatus != GattSessionStatus.Active)
                await active.Task.WaitAsync(TimeSpan.FromSeconds(6), token);
            report("Windows reported the iPhone GATT session active.");
        }
        catch (TimeoutException)
        {
            report("Windows has not reported an active iPhone GATT session yet; continuing discovery.");
        }
        finally
        {
            session.SessionStatusChanged -= StatusChanged;
        }
    }

    internal static async Task DiscoverWithRetryAsync(
        Func<CancellationToken, Task> discover, Action<string> report, CancellationToken token,
        Func<CancellationToken, Task>? recoverConnection = null)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await discover(token);
                token.ThrowIfCancellationRequested();
                return;
            }
            catch (DirectGattUnavailableException e)
            {
                token.ThrowIfCancellationRequested();
                report($"Retrying iPhone GATT discovery after a temporary failure: {e.Message}");
                if (recoverConnection != null)
                {
                    await recoverConnection(token);
                    recoverConnection = null;
                }
                await Task.Delay(750, token);
            }
        }
    }

    internal async Task DiscoverCharacteristicsAsync(CancellationToken token)
    {
        var result = await phone!.GetGattServicesForUuidAsync(ServiceId, BluetoothCacheMode.Uncached).AsTask(token);
        var services = result.Services;
        bool retainFirst = false;
        try
        {
            string failure = $"iPhone service lookup: {result.Status}. Matching services: {services.Count}.";
            if (result.Status == GattCommunicationStatus.Unreachable ||
                result.Status == GattCommunicationStatus.Success && services.Count == 0)
                throw new DirectGattUnavailableException(failure);
            if (result.Status != GattCommunicationStatus.Success)
                throw new InvalidOperationException(failure);

            var candidate = services[0];
            var write = await FindCharacteristic(candidate, RequestId, GattCharacteristicProperties.Write, "request", token);
            var read = await FindCharacteristic(candidate, ReceiptId, GattCharacteristicProperties.Read, "receipt", token);
            token.ThrowIfCancellationRequested();
            service = candidate;
            retainFirst = true;
            request = write;
            receipt = read;
        }
        finally
        {
            for (int i = retainFirst ? 1 : 0; i < services.Count; i++)
                services[i].Dispose();
        }
    }

    private static async Task<GattCharacteristic> FindCharacteristic(
        GattDeviceService candidate, Guid id, GattCharacteristicProperties property, string description, CancellationToken token)
    {
        var result = await candidate.GetCharacteristicsForUuidAsync(id, BluetoothCacheMode.Uncached).AsTask(token);
        if (result.Status == GattCommunicationStatus.Success)
        {
            var match = result.Characteristics.FirstOrDefault(c => c.CharacteristicProperties.HasFlag(property));
            if (match != null)
                return match;
            if (result.Characteristics.Count != 0)
                throw new InvalidOperationException($"iPhone {description} characteristic has incompatible properties.");
        }
        string failure = $"iPhone {description} characteristic lookup: {result.Status}. Usable characteristic missing.";
        if (result.Status is GattCommunicationStatus.Unreachable or GattCommunicationStatus.Success)
            throw new DirectGattUnavailableException(failure);
        throw new InvalidOperationException(failure);
    }

    internal async Task WriteAsync(byte[] packet, CancellationToken token)
    {
        using var writer = new DataWriter();
        writer.WriteBytes(packet);
        var result = await request!.WriteValueWithResultAsync(
            writer.DetachBuffer(), GattWriteOption.WriteWithResponse).AsTask(token);
        if (result.Status != GattCommunicationStatus.Success)
            throw new InvalidOperationException($"iPhone request write: {result.Status}. Protocol error: {result.ProtocolError?.ToString() ?? "none"}.");
    }

    internal async Task<byte[]> ReadAsync(CancellationToken token)
    {
        var result = await receipt!.ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(token);
        if (result.Status != GattCommunicationStatus.Success)
            throw new InvalidOperationException($"iPhone receipt read: {result.Status}. Protocol error: {result.ProtocolError?.ToString() ?? "none"}.");
        if (result.Value?.Length != 20)
            throw new InvalidOperationException("The iPhone returned an invalid receipt length.");

        using var reader = DataReader.FromBuffer(result.Value);
        var bytes = new byte[20];
        reader.ReadBytes(bytes);
        return bytes;
    }

    public void Dispose()
    {
        using var ownedPhone = phone;
        using var ownedService = service;
        using var ownedSession = maintainedSession;
        phone = null;
        service = null;
        maintainedSession = null;
        if (ownedSession?.MaintainConnection == true)
            ownedSession.MaintainConnection = false;
    }
}

internal sealed class DirectBleResetTransport(string deviceId, byte[] key, Action<string> report) : IPhoneResetTransport
{
    private readonly DirectGattSession session = new();
    public bool ReceiptConfirmed { get; private set; }
    public int CompanionWaitSeconds => 20;
    public int RequestSeconds => 10;

    public async Task PrepareBluetooth(CancellationToken token)
    {
        await session.OpenAsync(deviceId, token);
        report("Saved direct iPhone identity opened");
    }

    public async Task WaitForCompanion(CancellationToken token)
    {
        await DirectGattSession.DiscoverWithRetryAsync(session.DiscoverCharacteristicsAsync, report, token,
            ct => session.MaintainConnectionAsync(report, ct));
        report("PC-initiated iPhone GATT service and characteristics verified");
    }

    public async Task SendReset(CancellationToken token)
    {
        await DirectBleExchange.Exchange(key, verifyOnly: false, async (packet, ct) =>
        {
            report("Submitting one PC-initiated BLE reset with response");
            await session.WriteAsync(packet, ct);
            report("iPhone acknowledged the write; checking the authenticated scheduling receipt");
        }, session.ReadAsync, token);
        ReceiptConfirmed = true;
        report("Authenticated iPhone scheduling receipt verified");
    }

    public void Dispose()
    {
        try { session.Dispose(); }
        finally { CryptographicOperations.ZeroMemory(key); }
    }
}
