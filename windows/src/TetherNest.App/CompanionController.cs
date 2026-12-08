using System.Diagnostics;
using System.Security.Cryptography;
using TetherNest.Core;

namespace TetherNest;
public sealed partial class MainForm
{
    private readonly ConnectionCoordinator connectionCoordinator=new();
    private CompanionSettings companionSettings=new(false,[]);
    private BleHost? bleHost;
    private Task<BleHost>? bleStarting;
    private string? companionStartupError;
    private readonly CancellationTokenSource companionLifetime=new();
    private string connectionTiming="No integrated BLE attempt yet.";
    private void InitializeCompanion()
    {
        try { companionSettings = CompanionSettings.Load(); }
        catch (Exception e) { companionStartupError = CompanionStartupMessage(e); }
    }
    private Task<BleHost> EnsureBleHost()
    {
        if (bleHost != null)
            return Task.FromResult(bleHost);
        if (bleStarting == null || bleStarting.IsFaulted || bleStarting.IsCanceled)
        {
            companionStartupError = null;
            bleStarting = StartHost();
        }
        return bleStarting;
    }
    private async Task<BleHost> StartHost()
    {
        var key=CompanionSettings.LoadKey();
        using var setup=CancellationTokenSource.CreateLinkedTokenSource(companionLifetime.Token);setup.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var started = await BleHost.StartAsync(key, setup.Token);
            if (companionLifetime.IsCancellationRequested)
            {
                started.Dispose();
                companionLifetime.Token.ThrowIfCancellationRequested();
            }
            companionStartupError = null;
            return bleHost = started;
        }
        catch (OperationCanceledException e) when (!companionLifetime.IsCancellationRequested)
        {
            throw new TimeoutException("Windows did not start Bluetooth in time. Select Settings → Advanced → Bluetooth troubleshooting to retry.", e);
        }
        catch (Exception e) when (e is not (OperationCanceledException or CryptographicException))
        {
            throw new InvalidOperationException($"{Friendly(e)} Select Settings → Advanced → Bluetooth troubleshooting to retry.", e);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
    private IPhoneResetTransport CreateResetTransport(Action<string> report, bool legacyListener)
    {
        if (legacyListener)
        {
            report("Using the older Windows GATT listener for this attempt");
            return new LegacyBleResetTransport(ct => EnsureBleHost().WaitAsync(ct), report);
        }

        // Choose one transport before sending. Even without a receipt, a direct write may have reached iOS.
        report("Using the saved PC-initiated iPhone link for this attempt");
        byte[] key = CompanionSettings.LoadKey();
        try
        {
            string identity = DirectPhoneLink.Load(key) ??
                throw new InvalidOperationException("The saved iPhone link is missing. Go to Settings → Link your iPhone.");
            return new DirectBleResetTransport(identity, key, report);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
    }

    private static string CompanionStartupMessage(Exception e) => e is CryptographicException
        ? "Pairing code could not be opened. Go to Settings → Advanced → Bluetooth troubleshooting."
        : Friendly(e);

    private void SelectSourceKey(string key)
    {
        int index=source.Items.Cast<InternetSource>().ToList().FindIndex(x=>x.Key==key);if(index>=0)source.SelectedIndex=index;
    }
    private async void OnManualCompanionConnect(object? sender, EventArgs e) =>
        await RunCompanionConnection(false);

    private async Task<string> RunCompanionConnection(
        bool wake, bool fromSource = false, CancellationToken wakeCancellation = default, bool legacyListener = false)
    {
        if (busy || connectionCoordinator.IsRunning || exitRequested || (selectingSource && !fromSource))
            return "Skipped because another operation is active or TetherNest is closing.";
        if (wake && !companionSettings.WakeEnabled)
            return "Disabled in Settings → Wake recovery.";
        if (!wake && File.Exists(PhoneBackend.RadioJournal))
        {
            lastMessage = HotspotFeedback.BluetoothRestoreRequired;
            UpdateControls();
            return lastMessage;
        }
        bool keySaved = CompanionSettings.HasKey;
        if (!wake && !legacyListener && (phoneSettings == null || !keySaved || !DirectPhoneLink.IsSaved))
        {
            await ConfigureIPhoneLink(fromSource: fromSource);
            return "Link your iPhone before connecting.";
        }
        if (legacyListener && (!keySaved || phoneSettings == null))
        {
            lastMessage = "Save the iPhone hotspot and Companion pairing code before using the older listener.";
            UpdateControls();
            return lastMessage;
        }

        bool wasSelecting = selectingSource;
        selectingSource = true;
        verifiedConnection = null;
        retrySourceKey = "iphone";
        var clock = Stopwatch.StartNew();
        var events = new List<string>();
        string result = "";
        HotspotStage? stage = null;
        TimeSpan stageStarted = TimeSpan.Zero;
        bool receiptConfirmed = false;

        void Report(string message)
        {
            if (IsDisposed)
                return;
            events.Add($"{clock.Elapsed.TotalSeconds:F2}s · {message}");
            connectionTiming = string.Join(Environment.NewLine, events);
        }

        void ShowProgress(string message)
        {
            if (IsDisposed)
                return;
            phoneProgress = message;
            UpdateControls();
        }

        void SetStage(HotspotStage next)
        {
            stage = next;
            stageStarted = clock.Elapsed;
            string progress = HotspotFeedback.Progress(next);
            Report($"Stage: {next}");
            ShowProgress(progress);
        }

        void RecordFailure(Exception error)
        {
            string phase = stage?.ToString() ?? "Connection setup";
            string receipt = receiptConfirmed ? "confirmed" : "not recorded";
            Report($"Stopped at {phase} after {(clock.Elapsed - stageStarted).TotalSeconds:F2}s in stage. Scheduling receipt: {receipt}. {error.GetType().Name}: {error.Message}");
        }

        Mutex? ownership = null;
        bool held = false;
        try
        {
            while (refreshing)
                await Task.Delay(25, wakeCancellation);
            wakeCancellation.ThrowIfCancellationRequested();
            if (state == "sharing" && !await StopSharing())
                return $"Could not stop sharing. {lastMessage}";
            wakeCancellation.ThrowIfCancellationRequested();
            if (state != "idle" || File.Exists(RecoveryJournal.FilePath))
                throw new InvalidOperationException("Restore or stop sharing before connecting.");


            broker?.Dispose();
            broker = null;
            ownership = new Mutex(false, @"Global\TetherNest.Sharing.v1");
            try { held = ownership.WaitOne(0); }
            catch (AbandonedMutexException) { held = true; }
            if (!held)
                throw new InvalidOperationException("Another TetherNest operation is active.");
            if (WindowsNetwork.Roles().Count != 0)
                throw new InvalidOperationException("Existing sharing must be stopped before changing the source.");

            busy = true;
            phoneRetry = true;
            phoneCancellation = CancellationTokenSource.CreateLinkedTokenSource(wakeCancellation);
            lastMessage = "";
            Report(wake ? "Wake recovery started" : "Manual Connect started");
            ShowProgress(wake ? "Checking preferred Wi-Fi…" : "Connecting to iPhone hotspot…");

            bool ran = await connectionCoordinator.Run(wake, async token =>
            {
                Report("Allowing preferred Wi-Fi to reconnect");
                var preferred = await TryPreferredWifi(Report, token);
                if (preferred == null)
                    return false;

                retryWifi = preferred;
                SelectSourceKey("wifi");
                Report("Preferred Wi-Fi internet verified (no BLE reset)");
                result = "Preferred Wi-Fi online · internet verified";
                verifiedConnection = (ConnectionIdentity(preferred.InterfaceId, preferred.Name), result);
                return true;
            }, async token =>
            {
                if (File.Exists(PhoneBackend.RadioJournal))
                    throw new InvalidOperationException(HotspotFeedback.BluetoothRestoreRequired);
                var settings = phoneSettings ??
                    throw new InvalidOperationException(HotspotFeedback.LinkSetupRequired);
                if (!CompanionSettings.HasKey || (!legacyListener && !DirectPhoneLink.IsSaved))
                    throw new InvalidOperationException(HotspotFeedback.LinkSetupRequired);

                using var transport = CreateResetTransport(Report, legacyListener);
                var backend = new HotspotConnectionBackend(settings, transport, Report);
                try
                {
                    await BleHotspotConnection.Connect(backend, settings.Profile, SetStage, Report, token);
                    SelectSourceKey("iphone");
                    result = "iPhone hotspot connected · internet verified";
                    verifiedConnection = (ConnectionIdentity(settings.InterfaceId, settings.Profile), result);
                    if (!transport.ReceiptConfirmed && stage == HotspotStage.VerifyingInternet)
                        Report("No scheduling receipt recorded; internet was independently verified");
                }
                finally
                {
                    receiptConfirmed = transport.ReceiptConfirmed;
                }
            }, phoneCancellation.Token);

            if (!ran)
                return "Skipped because another connection attempt is active.";

            phoneRetry = false;
            if (!IsDisposed)
                StartProbe();
            return result;
        }
        catch (Exception e)
        {
            RecordFailure(e);
            bool cancelled = e is OperationCanceledException &&
                (wakeCancellation.IsCancellationRequested || phoneCancellation?.IsCancellationRequested == true);
            lastMessage = cancelled ? "Connection cancelled."
                : HotspotFeedback.Failure(stage, receiptConfirmed, CompanionStartupMessage(e), e is OperationCanceledException);
            phoneRetry = true;
            return lastMessage;
        }
        finally
        {
            phoneCancellation?.Dispose();
            phoneCancellation = null;
            busy = false;
            if (held)
                ownership!.ReleaseMutex();
            ownership?.Dispose();
            selectingSource = wasSelecting;
            if (!IsDisposed)
            {
                await RefreshStatus();
                if (!IsDisposed)
                    UpdateControls();
            }
        }
    }
    private async Task<WifiProfile?> TryPreferredWifi(Action<string> report,CancellationToken token)
    {
        var candidates=companionSettings.Preferred.Where(p=>p.InterfaceId!=phoneSettings?.InterfaceId||p.Name!=phoneSettings.Profile).ToArray();
        if(candidates.Length==0)return null;
        using var wifi=new WifiNative();
        var saved=await WlanWakeRetry.Run(wifi.Profiles,token);candidates=candidates.Where(saved.Contains).ToArray();
        var initial=new Dictionary<Guid,string?>();
        foreach(var id in candidates.Select(p=>p.InterfaceId).Distinct())initial[id]=await WlanWakeRetry.Run(()=>wifi.Current(id),token);
        // First give Windows' own reconnect a chance, without issuing any joins.
        var grace=Stopwatch.StartNew();
        while(grace.Elapsed<TimeSpan.FromSeconds(4)) {
            foreach(var candidate in candidates) {
                var current=await WlanWakeRetry.Run(()=>wifi.Current(candidate.InterfaceId),token);
                if(current==candidate.Name&&await InternetProbe.Verify(candidate.InterfaceId,token,TimeSpan.FromSeconds(3))) return candidate;
            }
            await Task.Delay(500,token);
        }
        await WlanWakeRetry.Run(()=>{wifi.RequestScan();return true;},token);await Task.Delay(4000,token);
        var nearby=await WlanWakeRetry.Run(wifi.Available,token);
        foreach(var candidate in candidates.Where(p=>nearby.Any(n=>n.InterfaceId==p.InterfaceId&&n.Profile==p.Name&&n.Connectable))) {
            var current=await WlanWakeRetry.Run(()=>wifi.Current(candidate.InterfaceId),token);
            if(current!=initial[candidate.InterfaceId]&&current!=candidate.Name&&current!=null)
                throw new InvalidOperationException("Wi-Fi changed outside TetherNest during wake recovery; it was left alone.");
            report("Trying preferred Wi-Fi");
            using var attempt=CancellationTokenSource.CreateLinkedTokenSource(token);attempt.CancelAfter(TimeSpan.FromSeconds(6));
            try {
                await WlanAssociation.Join(candidate,report,attempt.Token);
                if(await InternetProbe.Verify(candidate.InterfaceId,attempt.Token,TimeSpan.FromSeconds(3))) return candidate;
            }catch(OperationCanceledException)when(!token.IsCancellationRequested){ }
        }
        return null;
    }
}
