using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

namespace TetherNest;

internal sealed class BleAdvertisementStartup
{
    private readonly object gate = new();
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private GattServiceProviderAdvertisementStatus lastStatus = GattServiceProviderAdvertisementStatus.Created;
    private BluetoothError? lastError;

    internal string LastResult
    {
        get
        {
            lock (gate)
                return Describe(lastStatus, lastError);
        }
    }

    internal bool IsAdvertising
    {
        get
        {
            lock (gate)
                return lastError == BluetoothError.Success && IsStarted(lastStatus);
        }
    }

    internal void Observe(GattServiceProviderAdvertisementStatus status, BluetoothError error)
    {
        lock (gate)
        {
            lastStatus = status;
            lastError = error;
            if (started.Task.IsCompleted)
                return;

            if (error != BluetoothError.Success)
                started.TrySetException(new InvalidOperationException($"Bluetooth advertising failed ({Describe(status, error)})."));
            else if (IsStarted(status))
                started.TrySetResult();
            // This adapter can report Aborted/Success and then Started for the same request.
        }
    }

    internal async Task WaitAsync(CancellationToken cancellation)
    {
        try
        {
            await started.Task.WaitAsync(cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw new TimeoutException($"Bluetooth advertising did not start before the deadline ({LastResult}).");
        }
    }

    // Initial startup may have succeeded long before the current connection attempt.
    internal async Task WaitForAvailabilityAsync(
        Func<GattServiceProviderAdvertisementStatus> currentStatus,
        Func<bool> hasSubscriber,
        Action readvertise,
        CancellationToken cancellation)
    {
        bool requested = false;
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            if (hasSubscriber())
                return;

            var status = currentStatus();
            if (IsStarted(status))
                return;

            if (!requested && CanReadvertise(status))
            {
                requested = true;
                readvertise();
            }

            await Task.Delay(150, cancellation);
        }
    }

    private bool CanReadvertise(GattServiceProviderAdvertisementStatus status)
    {
        if (status == GattServiceProviderAdvertisementStatus.Stopped)
            return true;

        lock (gate)
        {
            // Aborted/Success is a transient observed on the ZenBook. Wait for Windows to settle.
            return status == GattServiceProviderAdvertisementStatus.Aborted && lastStatus == status &&
                lastError is { } error && error != BluetoothError.Success;
        }
    }

    private static bool IsStarted(GattServiceProviderAdvertisementStatus status) =>
        status is GattServiceProviderAdvertisementStatus.Started
            or GattServiceProviderAdvertisementStatus.StartedWithoutAllAdvertisementData;

    private static string Describe(GattServiceProviderAdvertisementStatus status, BluetoothError? error) =>
        $"status: {status}, Bluetooth error: {(error is { } value ? $"{value} ({(int)value})" : "no event reported")}";
}
