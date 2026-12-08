using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

using TetherNest.Core;
namespace TetherNest;
internal sealed class BleHost : IDisposable
{
    private readonly GattServiceProvider provider;
    private readonly GattLocalCharacteristic command;
    private readonly GattLocalCharacteristic receipt;
    private readonly byte[] key;
    private readonly ResetExchange exchange = new();
    private readonly BleAdvertisementStartup advertising = new();
    private readonly DateTimeOffset createdAt = DateTimeOffset.Now;
    private bool disposed;

    private BleHost(
        GattServiceProvider provider, GattLocalCharacteristic command, GattLocalCharacteristic receipt, byte[] key)
    {
        this.provider = provider;
        this.command = command;
        this.receipt = receipt;
        this.key = key.ToArray();
        receipt.WriteRequested += OnWriteRequested;
    }

    internal bool HasSubscriber => command.SubscribedClients.Count > 0;
    internal string AdvertisementDiagnostic
    {
        get
        {
            string history = $"Provider created {createdAt:HH:mm:ss zzz}; last event: {advertising.LastResult}";
            try
            {
                return $"{history}; current Windows status: {provider.AdvertisementStatus}; active subscriptions: {command.SubscribedClients.Count}";
            }
            catch (Exception e) when (e is COMException or InvalidOperationException)
            {
                return $"{history}; current Windows status unavailable ({e.GetType().Name})";
            }
        }
    }

    internal Task WaitForAvailabilityAsync(Action<string> report, CancellationToken cancellation) =>
        advertising.WaitForAvailabilityAsync(() => provider.AdvertisementStatus, () => HasSubscriber, () =>
        {
            report($"Windows advertising stopped or failed. Restarting advertising on the same provider ({AdvertisementDiagnostic})");
            StartAdvertising();
        }, cancellation);
    internal LegacyListenerState ListenerState
    {
        get
        {
            try
            {
                if (HasSubscriber)
                    return LegacyListenerState.Subscribed;
                return advertising.IsAdvertising ? LegacyListenerState.Advertising : LegacyListenerState.WaitingForWindows;
            }
            catch (Exception e) when (e is COMException or InvalidOperationException)
            {
                return LegacyListenerState.Unavailable;
            }
        }
    }


    internal static async Task<BleHost> StartAsync(byte[] key, CancellationToken cancellation)
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(cancellation);
        if (adapter is null || !adapter.IsLowEnergySupported || !adapter.IsPeripheralRoleSupported)
            throw new InvalidOperationException("The default Bluetooth adapter cannot host a BLE service.");

        var result = await GattServiceProvider.CreateAsync(ResetPacket.ServiceId).AsTask(cancellation);
        if (result.Error != BluetoothError.Success || result.ServiceProvider is null)
            throw new InvalidOperationException($"GATT service creation failed: {result.Error}.");

        var provider = result.ServiceProvider;
        var command = await AddCharacteristic(provider, ResetPacket.CommandId, GattCharacteristicProperties.Indicate, cancellation);
        var receipt = await AddCharacteristic(provider, ResetPacket.ReceiptId, GattCharacteristicProperties.Write, cancellation);
        var host = new BleHost(provider, command, receipt, key);
        try
        {
            provider.AdvertisementStatusChanged += host.OnAdvertisementStatusChanged;
            host.StartAdvertising();
            await host.advertising.WaitAsync(cancellation);
            return host;
        }
        catch
        {
            // Retain the startup error if Windows also rejects cleanup.
            try { host.Dispose(); }
            catch (Exception e) when (e is COMException or InvalidOperationException) { }
            throw;
        }
    }

    private void StartAdvertising()
    {
        try
        {
            provider.StartAdvertising(CreateAdvertisingParameters());
        }
        catch (Exception e)
        {
            throw new InvalidOperationException($"Bluetooth could not start advertising ({advertising.LastResult}). {e.Message}", e);
        }
    }

    internal static GattServiceProviderAdvertisingParameters CreateAdvertisingParameters()
    {
        // Public TN01 discovery marker. The reset exchange authenticates requests separately.
        using var serviceData = new DataWriter();
        serviceData.WriteBytes([0x54, 0x4E, 0x30, 0x31]);
        return new GattServiceProviderAdvertisingParameters
        {
            IsConnectable = true,
            IsDiscoverable = true,
            ServiceData = serviceData.DetachBuffer()
        };
    }

    private void OnAdvertisementStatusChanged(
        GattServiceProvider sender, GattServiceProviderAdvertisementStatusChangedEventArgs args) =>
        advertising.Observe(args.Status, args.Error);

    internal async Task<PendingReset> SendAsync(CancellationToken cancellation)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var pending=exchange.Begin(key);
        try {
            using var writer=new DataWriter();writer.WriteBytes(pending.Command);
            var results=await command.NotifyValueAsync(writer.DetachBuffer()).AsTask(cancellation);
            if (!results.Any(r => r.Status == GattCommunicationStatus.Success))
            {
                string status = string.Join(", ", results.Select(result => result.Status).Distinct());
                throw new InvalidOperationException($"BLE indication could not be delivered ({(status.Length == 0 ? "no subscribed clients" : status)}).");
            }
            return pending;
        } catch {exchange.End(pending);throw;}
    }
    internal void End(PendingReset request)=>exchange.End(request);

    private async void OnWriteRequested(GattLocalCharacteristic sender, GattWriteRequestedEventArgs args)
    {
        var deferral = args.GetDeferral();
        try
        {
            var request = await args.GetRequestAsync();
            if (request is null)
                return;

            if (request.Offset != 0 || request.Value.Length != 20) {request.RespondWithProtocolError(0x0D);return;}
            using var reader=DataReader.FromBuffer(request.Value);var actual=new byte[20];reader.ReadBytes(actual);
            if(!exchange.Accept(actual)){request.RespondWithProtocolError(0x03);return;}
            request.Respond();

        }
        catch (Exception) { /* Never log authentication material or peer identifiers. */ }
        finally
        {
            deferral.Complete();
        }
    }

    private static async Task<GattLocalCharacteristic> AddCharacteristic(
        GattServiceProvider provider, Guid id, GattCharacteristicProperties properties, CancellationToken cancellation)
    {
        var result = await provider.Service.CreateCharacteristicAsync(id, new GattLocalCharacteristicParameters
        {
            CharacteristicProperties = properties
        }).AsTask(cancellation);
        if (result.Error != BluetoothError.Success || result.Characteristic is null)
            throw new InvalidOperationException($"GATT characteristic creation failed: {result.Error}.");
        return result.Characteristic;
    }

    public void Dispose()
    {
        if(disposed)return;disposed=true;
        try
        {
            provider.AdvertisementStatusChanged -= OnAdvertisementStatusChanged;
            receipt.WriteRequested -= OnWriteRequested;
            provider.StopAdvertising();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
