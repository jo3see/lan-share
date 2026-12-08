using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TetherNest;

internal enum WindowsPowerEvent : uint
{
    Suspend = 4,
    ResumeFromUser = 7,
    ResumeAutomatic = 18
}

// Used on the UI thread. The first resume is accepted even if suspend predates registration.
internal sealed class SuspendResumeCycle
{
    private bool? suspended;

    internal bool Accept(WindowsPowerEvent powerEvent)
    {
        bool? next = powerEvent switch
        {
            WindowsPowerEvent.Suspend => true,
            WindowsPowerEvent.ResumeAutomatic or WindowsPowerEvent.ResumeFromUser => false,
            _ => null
        };
        if (next is null || next == suspended)
            return false;
        suspended = next;
        return true;
    }
}

internal sealed class WindowsPowerNotifications : IDisposable
{
    private const uint DeviceNotifyCallback = 2;
    private static readonly PowerCallback callback = Dispatch;
    private static readonly nint callbackPointer = Marshal.GetFunctionPointerForDelegate(callback);
    private static readonly ConcurrentDictionary<nint, Action<WindowsPowerEvent, DateTimeOffset>> receivers = new();
    private static int nextContext;

    private readonly nint context;
    private nint registration;

    internal WindowsPowerNotifications(Action<WindowsPowerEvent, DateTimeOffset> receiver)
    {
        context = Interlocked.Increment(ref nextContext);
        if (!receivers.TryAdd(context, receiver))
            throw new InvalidOperationException("Could not allocate a Windows power callback context.");
        try
        {
            var subscription = new SubscriptionParameters { Callback = callbackPointer, Context = context };
            uint error = PowerRegisterSuspendResumeNotification(DeviceNotifyCallback, ref subscription, out registration);
            if (error != 0)
                throw new Win32Exception((int)error);
            if (registration == 0)
                throw new InvalidOperationException("Windows returned an empty power notification registration.");
        }
        catch
        {
            receivers.TryRemove(context, out _);
            throw;
        }
    }

    internal bool IsRegistered => registration != 0;

    internal uint Unregister()
    {
        var handle = Interlocked.Exchange(ref registration, 0);
        if (handle == 0)
            return 0;

        // A late callback can safely find no receiver. The native delegate is rooted for the process lifetime.
        receivers.TryRemove(context, out _);
        return PowerUnregisterSuspendResumeNotification(handle);
    }

    public void Dispose()
    {
        uint error = Unregister();
        if (error != 0)
            Trace.TraceWarning($"Could not unregister Windows power notifications (error {error}).");
    }

    private static uint Dispatch(nint context, uint type, nint setting)
    {
        var powerEvent = (WindowsPowerEvent)type;
        if (powerEvent is not (WindowsPowerEvent.Suspend or WindowsPowerEvent.ResumeFromUser or WindowsPowerEvent.ResumeAutomatic))
            return 0;
        if (!receivers.TryGetValue(context, out var receiver))
            return 0;

        try
        {
            receiver(powerEvent, DateTimeOffset.Now);
        }
        catch (Exception e)
        {
            // No managed exception may escape a callback into PowrProf.
            Trace.TraceWarning($"Could not dispatch a Windows power notification: {e.Message}");
        }
        return 0;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate uint PowerCallback(nint context, uint type, nint setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct SubscriptionParameters
    {
        public nint Callback;
        public nint Context;
    }

    [DllImport("PowrProf.dll", ExactSpelling = true)]
    private static extern uint PowerRegisterSuspendResumeNotification(
        uint flags, ref SubscriptionParameters recipient, out nint registration);

    [DllImport("PowrProf.dll", ExactSpelling = true)]
    private static extern uint PowerUnregisterSuspendResumeNotification(nint registration);
}
