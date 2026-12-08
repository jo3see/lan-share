using TetherNest.Core;

namespace TetherNest;

internal enum LegacyListenerState
{
    NotStarted,
    Advertising,
    Subscribed,
    WaitingForWindows,
    Unavailable
}

internal static class HotspotFeedback
{
    internal const string UseHotspotAction = "Use iPhone hotspot";
    internal const string FindPhoneAction = "Find iPhone for setup";
    internal const string VerifyLinkAction = "Verify iPhone link";
    internal const string LookingForPhone = "Looking for your iPhone…";
    internal const string PhoneNotFound = "Couldn’t find your iPhone. Make sure Bluetooth is on and your iPhone is nearby, then try again.";
    internal const string TryingToReachPhone = "Trying to reach your iPhone…";
    private const string Retry = "Select " + UseHotspotAction + " to try again.";
    private const string PhoneUnreachable = "Couldn’t reach your iPhone. Make sure it’s nearby and Bluetooth is on.";
    internal const string LinkSetupRequired = "Set up your iPhone in Settings → Link your iPhone.";
    internal const string BluetoothRestoreRequired = "Bluetooth needs restoration. Go to Settings → Advanced → Bluetooth troubleshooting.";

    internal static string CompanionStatus(bool directLinkSaved, bool connecting) =>
        directLinkSaved || connecting ? "" : LinkSetupRequired;
    internal static string Progress(HotspotStage stage) => stage switch
    {
        HotspotStage.CheckingWifi => "Checking Windows Wi-Fi",
        HotspotStage.StartingBluetooth => "Starting Windows Bluetooth",
        HotspotStage.WaitingForCompanion => TryingToReachPhone,
        HotspotStage.SendingRequest => "Requesting the iPhone hotspot",
        HotspotStage.JoiningHotspot => "Joining the iPhone hotspot",
        HotspotStage.VerifyingInternet => "Checking internet through the iPhone",
        _ => throw new ArgumentOutOfRangeException(nameof(stage))
    };

    internal static string Failure(HotspotStage? stage, bool receiptConfirmed, string detail, bool timedOut)
    {
        return stage switch
        {
            HotspotStage.CheckingWifi when timedOut => $"Windows Wi-Fi was slow to respond. Make sure Wi-Fi is on. {Retry}",
            HotspotStage.StartingBluetooth when timedOut => $"Windows Bluetooth did not start in time. {Retry}",
            HotspotStage.WaitingForCompanion or HotspotStage.SendingRequest => PhoneUnreachable,
            HotspotStage.JoiningHotspot when receiptConfirmed =>
                "The iPhone responded, but Windows could not join its hotspot. " +
                (timedOut ? $"Check that Personal Hotspot is available on the iPhone. {Retry}" : $"{detail} {Retry}"),
            HotspotStage.JoiningHotspot => "Windows could not join the hotspot and did not receive an iPhone confirmation. " +
                (timedOut ? Retry : $"{detail} {Retry}"),
            HotspotStage.VerifyingInternet => "Windows joined the iPhone hotspot but could not verify internet. " +
                (timedOut ? $"Check cellular data on the iPhone. {Retry}" : $"{detail} {Retry}"),
            _ => detail
        };
    }
}
