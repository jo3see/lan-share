# TetherNest Rev 0.2 for Windows

Windows development beta, version `0.2.0-beta.1`. The previous Windows beta download was Rev 0.1. Rev 0.2 includes the top menu bar and the latest ZenBook development work.

## Downloads

- `TetherNest-Rev0.2-win-x64.zip` for 64-bit Intel and AMD Windows 11.
- `TetherNest-Rev0.2-win-arm64.zip` for Windows 11 on Arm.
- `SHA256SUMS.txt` to verify the ZIP files.

Quit any open instance from its tray menu, extract the matching ZIP, and run `TetherNest.exe`. The portable, unsigned builds include .NET 10. The Windows installer and an App Store build of Companion are future deliverables. See the [Windows guide](https://github.com/jo3see/lan-share/blob/tethernest-v0.2.0-beta.1/windows/README.md) for setup and build steps.

## What changed since Rev 0.1

- **Menu and tray.** File, Settings and About are at the top. Closing the window hides it in the tray. The tray has Connect, Open TetherNest and Exit. App icon option 7, Signal nest, is used in the window, executable and tray. Startup at sign-in is an explicit Settings preference.
- **In-window Settings.** The page keeps the current hotspot name, linking, startup, preferred Wi-Fi and wake recovery together. Advanced houses Bluetooth troubleshooting and connection diagnostics. Back returns to the connection pane, and pending edits prompt for Save, Discard or Cancel. The preferred Wi-Fi list scrolls on its own.
- **Internet Source.** Wi-Fi, iPhone and Ethernet have distinct choices and connection status. The themed Wi-Fi picker shows nearby networks, signal/security indicators and which networks are saved. Windows handles the initial sign-in for new Wi-Fi.
- **Companion connection.** The PC can reach a verified and saved iPhone link directly over Bluetooth LE, send one authenticated reset request, join its saved hotspot and verify internet. A healthy existing hotspot can skip the reset. Legacy Bluetooth modes remain under Advanced.
- **First-run setup.** The wizard guides Companion installation, Bluetooth verification and hotspot selection. Replacing a phone commits the new link only when the phone verifies and the hotspot is saved.
- **Wake recovery.** When enabled, Windows resume checks preferred saved Wi-Fi before attempting iPhone fallback. Timing and outcome are available in Connection diagnostics.
- **Sharing and diagnostics.** Select Wi-Fi, iPhone, or Ethernet as upstream and an eligible separate physical Ethernet port as the sharing destination. The existing owned-session rollback remains in place. Cloudflare latency continues in the tray. Shared Internet traffic reports the destination adapter's session traffic.

## Validation and remaining tests

The ARM64 and x64 builds each passed 163 checks on the ZenBook. The x64 checks ran under emulation. The same-window Settings page, keyboard Back, dirty edits, startup save, tray reopen, constrained layout and independent 60-network scrolling were tested in an isolated Windows desktop at 150% scaling. Earlier development runs exercised the locked-phone path on the ZenBook. A physical Intel/AMD run, repeated end-to-end wake tests, fresh onboarding with a matching Companion build, and the public installer/signing work remain open.

See [validation details](https://github.com/jo3see/lan-share/blob/tethernest-v0.2.0-beta.1/docs/validation/rev0.2-windows.md) and the [EliteBook handoff](https://github.com/jo3see/lan-share/blob/tethernest-v0.2.0-beta.1/docs/windows-development-handoff.md).

This is a Windows release. The original macOS LAN Share remains available through its existing release.
