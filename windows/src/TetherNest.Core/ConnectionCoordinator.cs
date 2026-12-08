using System.ComponentModel;
namespace TetherNest.Core;
public static class WlanWakeRetry
{
    public static bool IsRadioNotReady(Exception e)=>e is Win32Exception w&&unchecked((uint)w.NativeErrorCode)==0x80342002u;
    public static async Task<T> Run<T>(Func<T> action,CancellationToken token) {
        while(true){token.ThrowIfCancellationRequested();try{return action();}
            catch(Exception e)when(IsRadioNotReady(e)){await Task.Delay(250,token);}}
    }
}
public sealed class ConnectionCoordinator
{
    private readonly SemaphoreSlim gate=new(1,1);
    public bool IsRunning=>gate.CurrentCount==0;
    public async Task<bool> Run(bool wake,Func<CancellationToken,Task<bool>> preferred,Func<CancellationToken,Task> phone,CancellationToken token)
    {
        if(!await gate.WaitAsync(0,token))return false;
        try {
            if(wake) {
                using var grace=CancellationTokenSource.CreateLinkedTokenSource(token);grace.CancelAfter(TimeSpan.FromSeconds(15));
                try{if(await preferred(grace.Token))return true;}
                catch(OperationCanceledException)when(!token.IsCancellationRequested){ }
            }
            await phone(token);return true;
        }finally{gate.Release();}
    }
}
public enum HotspotStage
{
    CheckingWifi,
    StartingBluetooth,
    WaitingForCompanion,
    SendingRequest,
    JoiningHotspot,
    VerifyingInternet
}

public interface IHotspotBackend
{
    int CompanionWaitSeconds => 8;
    int RequestSeconds => 5;
    Task<string?> Current(CancellationToken token);
    Task<bool> Verify(CancellationToken token);
    Task PrepareBluetooth(CancellationToken token);
    Task WaitForCompanion(CancellationToken token);
    Task SendReset(CancellationToken token);
    Task Join(string profile, CancellationToken token);
}

public static class BleHotspotConnection
{
    public static async Task Connect(
        IHotspotBackend backend, string target, Action<HotspotStage> setStage, Action<string> report, CancellationToken token)
    {
        setStage(HotspotStage.CheckingWifi);
        string? original;
        using (var checking = Deadline(token, 12))
        {
            original = await backend.Current(checking.Token);
            if (original == target && await backend.Verify(checking.Token))
            {
                report("Hotspot already online (HTTPS 204)");
                return;
            }
        }

        setStage(HotspotStage.StartingBluetooth);
        // The application host has its own 15-second startup deadline. Allow it to report its error first.
        using (var startup = Deadline(token, 16))
            await backend.PrepareBluetooth(startup.Token);

        setStage(HotspotStage.WaitingForCompanion);
        using (var subscribe = Deadline(token, backend.CompanionWaitSeconds))
            await backend.WaitForCompanion(subscribe.Token);

        setStage(HotspotStage.SendingRequest);
        using (var send = Deadline(token, backend.RequestSeconds))
            await backend.SendReset(send.Token); // Send once. Wi-Fi retries never repeat the reset.

        setStage(HotspotStage.JoiningHotspot);
        using var wifi = Deadline(token, 30);
        bool joining = false;
        try
        {
            wifi.Token.ThrowIfCancellationRequested();
            var current = await backend.Current(wifi.Token);
            if (current != original && current != target && !(original == target && current == null))
                throw new InvalidOperationException("Wi-Fi changed outside TetherNest. The new selection was left alone.");

            if (current != target)
            {
                joining = true;
                await backend.Join(target, wifi.Token);
            }
            report("Associated with hotspot");

            setStage(HotspotStage.VerifyingInternet);
            while (true)
            {
                wifi.Token.ThrowIfCancellationRequested();
                if (await backend.Current(wifi.Token) != target)
                    throw new InvalidOperationException("Wi-Fi changed during verification.");
                if (await backend.Verify(wifi.Token))
                {
                    report("Internet verified (HTTPS 204)");
                    return;
                }
                await Task.Delay(500, wifi.Token);
            }
        }
        catch (Exception failure)
        {
            if (joining && original != null && original != target)
            {
                using var restore = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                try
                {
                    var current = await backend.Current(restore.Token);
                    if (current == null || current == target)
                    {
                        report("Restoring previous Wi-Fi");
                        await backend.Join(original, restore.Token);
                    }
                }
                catch (Exception restoreFailure)
                {
                    throw new InvalidOperationException(
                        "Connection did not complete and previous Wi-Fi could not be restored. Reconnect in Windows.",
                        new AggregateException(failure, restoreFailure));
                }
            }
            throw;
        }
    }

    private static CancellationTokenSource Deadline(CancellationToken token, int seconds)
    {
        token.ThrowIfCancellationRequested();
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(seconds));
        return deadline;
    }
}
