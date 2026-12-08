using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace TetherNest;

public sealed partial class MainForm
{
    private readonly SuspendResumeCycle powerCycle = new();
    private WindowsPowerNotifications? powerNotifications;
    private bool powerFallbackSubscribed;
    private DateTimeOffset? lastResumeReceived;
    private string powerNotificationStatus = "Not registered";
    private string wakeRecoveryOutcome = "No resume observed since launch.";
    private Task? wakeTask;
    private CancellationTokenSource? wakeWaiting;

    private void StartPowerNotifications()
    {
        try
        {
            powerNotifications = new WindowsPowerNotifications(PostPowerEvent);
            powerNotificationStatus = "Native Windows callback registered";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            string failure = e is Win32Exception native ? $"error {native.NativeErrorCode}: {native.Message}" : e.Message;
            powerNotificationStatus = $"Native callback registration failed ({failure}).";
            try
            {
                SystemEvents.PowerModeChanged += OnFallbackPowerEvent;
                powerFallbackSubscribed = true;
                powerNotificationStatus += " Using the Windows event fallback.";
            }
            catch (Exception fallback) when (fallback is InvalidOperationException or ExternalException)
            {
                powerNotificationStatus += $" Windows event fallback unavailable ({fallback.Message}).";
            }
        }
    }

    private void StopPowerNotifications()
    {
        powerNotifications?.Dispose();
        powerNotifications = null;
        if (powerFallbackSubscribed)
        {
            SystemEvents.PowerModeChanged -= OnFallbackPowerEvent;
            powerFallbackSubscribed = false;
        }
    }

    private void OnFallbackPowerEvent(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
            PostPowerEvent(WindowsPowerEvent.Suspend, DateTimeOffset.Now);
        else if (e.Mode == PowerModes.Resume)
            PostPowerEvent(WindowsPowerEvent.ResumeAutomatic, DateTimeOffset.Now);
    }

    private void PostPowerEvent(WindowsPowerEvent powerEvent, DateTimeOffset observedAt)
    {
        try
        {
            BeginInvoke((Action)(() => HandlePowerEvent(powerEvent, observedAt)));
        }
        catch (InvalidOperationException)
        {
            // The window can be destroyed while a callback is on its way to the UI.
        }
    }

    private void HandlePowerEvent(WindowsPowerEvent powerEvent, DateTimeOffset observedAt)
    {
        if (IsDisposed || Disposing || closing || exitRequested || !powerCycle.Accept(powerEvent))
            return;

        if (powerEvent == WindowsPowerEvent.Suspend)
        {
            if (wakeWaiting is { IsCancellationRequested: false } pending)
            {
                pending.Cancel();
                wakeRecoveryOutcome = "Interrupted by the next suspend.";
            }

            phoneCancellation?.Cancel();
            // Keep the existing GATT service and advertisement alive through sleep.
            if (state == "sharing" && !busy)
                _ = StopSharing();
            return;
        }

        lastResumeReceived = observedAt;
        _ = RefreshStatus();
        QueueWakeRecovery();
    }

    private void QueueWakeRecovery()
    {
        if (!companionSettings.WakeEnabled)
        {
            wakeRecoveryOutcome = "Disabled in Settings → Wake recovery.";
            return;
        }

        // A new sleep can interrupt a previous attempt while its cleanup is still running.
        // Queue the new cycle behind that cleanup so it is not lost or run concurrently.
        var previous = wakeTask;
        var request = new CancellationTokenSource();
        wakeWaiting = request;
        wakeRecoveryOutcome = "Waiting for the connection check to start.";
        wakeTask = ResumeWhenReady(previous, request);
    }

    private async Task ResumeWhenReady(Task? previous, CancellationTokenSource request)
    {
        var token = request.Token;

        void SetOutcome(string outcome)
        {
            if (ReferenceEquals(wakeWaiting, request) && !IsDisposed)
                wakeRecoveryOutcome = outcome;
        }

        try
        {
            var clock = Stopwatch.StartNew();
            while (previous is { IsCompleted: false } || busy || selectingSource || refreshing)
            {
                if (clock.Elapsed > TimeSpan.FromSeconds(20))
                {
                    SetOutcome("Deferred because another operation was still finishing.");
                    return;
                }
                await Task.Delay(200, token);
            }

            token.ThrowIfCancellationRequested();
            if (IsDisposed || Disposing || closing || exitRequested)
                return;

            SetOutcome("Checking preferred Wi-Fi before iPhone fallback.");
            SetOutcome(await RunCompanionConnection(wake: true, wakeCancellation: token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            SetOutcome("Cancelled before recovery completed.");
        }
        catch (Exception e)
        {
            SetOutcome(Friendly(e));
        }
        finally
        {
            if (ReferenceEquals(wakeWaiting, request))
                wakeWaiting = null;
            request.Dispose();
        }
    }
}
