using System.Diagnostics;
using TetherNest.Core;
namespace TetherNest;
internal static class WlanAssociation
{
    internal static async Task Join(WifiProfile target,Action<string> report,CancellationToken token)
    {
        using var wifi=new WifiNative();
        var profiles=await WlanWakeRetry.Run(wifi.Profiles,token);
        if(!profiles.Contains(target))throw new InvalidOperationException("The saved Wi-Fi profile is missing. Update Settings → Link your iPhone or Settings → Wake recovery.");
        var original=await WlanWakeRetry.Run(()=>wifi.Current(target.InterfaceId),token);
        var clock=Stopwatch.StartNew();TimeSpan nextJoin=TimeSpan.Zero;
        while(true) {
            token.ThrowIfCancellationRequested();
            var current=await WlanWakeRetry.Run(()=>wifi.Current(target.InterfaceId),token);
            if(current==target.Name)return;
            if(current!=null&&current!=original)throw new InvalidOperationException("Wi-Fi changed outside TetherNest; the new selection was left alone.");
            bool associating=await WlanWakeRetry.Run(()=>wifi.IsAssociating(target.InterfaceId),token);
            if(!associating&&clock.Elapsed>=nextJoin) {
                await WlanWakeRetry.Run(()=>{wifi.Connect(target);return true;},token);
                report("Wi-Fi join requested");nextJoin=clock.Elapsed+TimeSpan.FromSeconds(4);
            }
            await Task.Delay(500,token);
        }
    }
}
internal interface IPhoneResetTransport : IDisposable
{
    bool ReceiptConfirmed { get; }
    int CompanionWaitSeconds => 8;
    int RequestSeconds => 5;
    Task PrepareBluetooth(CancellationToken token);
    Task WaitForCompanion(CancellationToken token);
    Task SendReset(CancellationToken token);
}

internal sealed class HotspotConnectionBackend(
    PhoneSettings settings, IPhoneResetTransport transport, Action<string> report) : IHotspotBackend
{
    public int CompanionWaitSeconds => transport.CompanionWaitSeconds;
    public int RequestSeconds => transport.RequestSeconds;
    public Task<string?> Current(CancellationToken token) =>
        WlanWakeRetry.Run(() => { using var wifi = new WifiNative(); return wifi.Current(settings.InterfaceId); }, token);
    public async Task<bool> Verify(CancellationToken token) =>
        await Current(token) == settings.Profile &&
        await InternetProbe.Verify(settings.InterfaceId, token, TimeSpan.FromSeconds(3)) &&
        await Current(token) == settings.Profile;
    public Task Join(string profile, CancellationToken token) => WlanAssociation.Join(new(settings.InterfaceId, profile), report, token);
    public Task PrepareBluetooth(CancellationToken token) => transport.PrepareBluetooth(token);
    public Task WaitForCompanion(CancellationToken token) => transport.WaitForCompanion(token);
    public Task SendReset(CancellationToken token) => transport.SendReset(token);
}

internal sealed class LegacyBleResetTransport(
    Func<CancellationToken, Task<BleHost>> getHost, Action<string> report) : IPhoneResetTransport
{
    private BleHost? host;
    private PendingReset? request;
    private readonly CancellationTokenSource observing=new();
    private bool disposed;
    public bool ReceiptConfirmed=>request?.Receipt.IsCompletedSuccessfully==true;
    public async Task PrepareBluetooth(CancellationToken token)
    {
        host = await getHost(token);
        try
        {
            await host.WaitForAvailabilityAsync(report, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            report($"Provider was unavailable when its readiness wait ended ({host.AdvertisementDiagnostic})");
            throw;
        }
        report($"BLE provider ready ({host.AdvertisementDiagnostic})");
    }

    public async Task WaitForCompanion(CancellationToken token)
    {
        try
        {
            while (!host!.HasSubscriber)
                await Task.Delay(200, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            report($"Subscription wait ended without a subscriber ({host!.AdvertisementDiagnostic})");
            throw;
        }
        report("Companion subscribed to the Windows GATT service");
    }

    public async Task SendReset(CancellationToken token)
    {
        request = await host!.SendAsync(token);
        report("BLE reset indication delivered (one request)");
        _ = Observe(request);
    }
    private async Task Observe(PendingReset pending) {
        try{await pending.Receipt.WaitAsync(observing.Token);if(!disposed)report("iPhone acknowledged notification scheduling");}
        catch(OperationCanceledException){}
    }
    public void Dispose(){disposed=true;observing.Cancel();if(request!=null)host!.End(request);observing.Dispose();}
}
