# TetherNest Windows development handoff for the EliteBook

## Start here

Continue from `jo3see/lan-share`, branch `main`. The published Windows checkpoint is `tethernest-v0.2.0-beta.1`. The older GitHub Windows download was Rev 0.1, whose source has no menu bar. In Rev 0.2 the main window shows **File / Settings / About**, and Settings opens within the same window with a Back arrow.

Use the [Rev 0.2 prerelease](https://github.com/jo3see/lan-share/releases/tag/tethernest-v0.2.0-beta.1) and choose `TetherNest-Rev0.2-win-x64.zip` if the EliteBook reports an x64-based processor. Quit the old copy via **Exit** before launching the newly extracted `TetherNest.exe`. The app is single-instance for the Windows session, so launching a new executable while the old one is running can show the old window again. Use Windows **Settings → System → About** to confirm architecture if needed.

For source development, use this GitHub repository. If Codex already created an EliteBook checkout, first inspect its status, remote, current commit and tags. Preserve local work. A clean clone of the published checkpoint is an easy reference when the existing checkout contains uncommitted edits.

~~~powershell
git clone https://github.com/jo3see/lan-share.git TetherNest
Set-Location TetherNest
git log -1 --oneline
git show --no-patch tethernest-v0.2.0-beta.1
.\windows\build.ps1 -RuntimeIdentifier win-x64 -SelfContained -OutputDirectory .\windows\out-elitebook-x64
.\windows\tests\TetherNest.Tests\bin\Release\net10.0-windows10.0.19041.0\win-x64\TetherNest.Tests.exe
~~~

To produce the self-contained single executable used in the portable release, run this from the repository root on the matching source checkout.

~~~powershell
dotnet publish .\windows\src\TetherNest.App\TetherNest.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false -o .\windows\out-release-x64
~~~

The [Windows guide](../windows/README.md), [release notes](releases/tethernest-v0.2.0-beta.1.md), and [validation record](validation/rev0.2-windows.md) describe this baseline.

## Where the project stands

- **Windows app.** C# Windows Forms, .NET 10, `net10.0-windows10.0.19041.0`. `TetherNest.App` owns UI, Windows integration and the elevation broker. `TetherNest.Core` holds connection, transport and sharing state-machine logic. `TetherNest.Tests` is the no-argument console test harness. The runtime targets are `win-arm64` and `win-x64`. The project has no 32-bit x86 build target.
- **Distribution.** Rev 0.2 has two portable, unsigned, self-contained Windows ZIPs. There is no MSI, MSIX, signed Windows installer, or installer-based startup in this checkpoint. The app has an optional current-user sign-in setting and can stay in the notification area after closing its window.
- **Windows networking.** Native WLAN scans nearby networks and connects saved profiles. Windows handles first-time network credentials. Ethernet is verified via a separate HTTPS probe on the selected interface. Ethernet is the implemented sharing output. Windows controls system route priority and VPN policy.
- **iPhone and Mac.** The Swift iOS Companion prototype belongs to the separate Mac/Xcode development checkout. Its source, Apple signing assets, distribution and App Store status are outside this Windows repository checkpoint. Arrange the compatible prototype through the Mac project. The older Swift sources in this repository are the macOS LAN Share utility and its privileged helper.
- **Current experience.** Normal manual Connect uses the saved direct Bluetooth LE link, then Windows Wi-Fi. Wake recovery is opt-in and checks preferred Wi-Fi first. The Windows setup wizard has an App Store placeholder, an authenticated pairing-code step, and the existing Shortcut and hotspot instructions. Automatic creation, enabling and notification suppression for phone-side Shortcut automations have not been established as supported release behavior.

## Windows code map

All paths below are relative to the repository root.

| Area | Source and entry point |
| --- | --- |
| Single-instance app, broker dispatch | `windows/src/TetherNest.App/Program.cs`, `Main`. The desktop session mutex is shared by builds of the app. |
| Main window, live status, and exit | `windows/src/TetherNest.App/MainForm.cs`, constructor, `RefreshStatus`, `UpdateControls`, `ShowFromTray`, `RequestExit`, and `OnClosing`. The menu contains File, Settings and About. |
| Tray and Settings navigation | `windows/src/TetherNest.App/SettingsForms.cs`, `SettingsNavigation.CreateTray`, `TetherNestSettingsPage`, `ConfigureSettings`, `LeaveSettings`, and `SaveSettings`. Preferred Wi-Fi is a fixed-height checklist. Normal and constrained layouts share the same main window. |
| Manual hotspot connection | `windows/src/TetherNest.App/CompanionController.cs`, `OnManualCompanionConnect` → `RunCompanionConnection`. The iPhone source uses the same path from `MainForm.SelectSource`. The coordinator gates concurrent operations and protects pending sharing recovery. |
| Sleep and wake | `windows/src/TetherNest.App/MainForm.Power.cs`, `StartPowerNotifications`, `HandlePowerEvent`, `QueueWakeRecovery`, and `ResumeWhenReady`. `WindowsPowerNotifications.cs` integrates the native callback and coalesces resume events. PowerModeChanged is the fallback. |
| Preferred networks | `CompanionController.TryPreferredWifi` and `CompanionSettings.cs`. Wake checks configured Windows profiles and HTTPS. A working preferred network skips the phone reset. |
| Wi-Fi discovery and switching | `WifiNative.cs` calls Windows WLAN APIs. `VisibleWifi.cs` merges scan results. `WifiPickerForm.cs` shows the current, saved and nearby networks. `MainForm.SelectSource` and Core's `WifiConnection.cs` preserve the previous association on failed/cancelled joins when the app still owns that change. |
| Source and destination choices | `InternetSources.cs` builds Wi-Fi, iPhone and physical Ethernet entries and filters eligible sharing outputs. `MainForm.VerifySelectedSource` checks the chosen source. Initiation uses `SelectionChangeCommitted` so ordinary list refresh cannot initiate a connection. |
| Link enrollment and recovery | `PhoneSetupWizard.cs`, `PhoneLinkSetup.cs`, and `DirectPhoneLink.cs`. Verification and saved hotspot selection precede replacing the existing link. A combined Windows-user-protected link record and migration reads support older checkpoints. |
| Direct Bluetooth exchange | `DirectPhoneLink.cs`, `DirectGattSession`, `DirectBleResetTransport`, and Core’s `DirectBleExchange.cs` and `ResetPacket.cs`. |
| Older Bluetooth workflows | `BleHost.cs`, `BleAdvertisementStartup.cs`, `BleConnectionBackend.cs`, `PhoneBackend.cs`, and `IPhoneLinkForm` in `SettingsForms.cs`. These cover the older Windows BLE listener and explicit Bluetooth radio restart/recovery. |
| Cloudflare, internet and diagnostics | `MainForm.ProbeLoop` pings 1.1.1.1. `InternetProbe.Verify` uses interface-bound HTTPS. `MainForm.ShowDetails` exposes adapter roles, timing, wake events and recovery state. |
| Internet Connection Sharing | `Broker.cs`, `WindowsNetwork.cs`, `RecoveryJournal.cs`, and Core’s `SharingSession.cs` / `AutomaticAddressRestoration.cs`. Keep the ownership check and pre-change journal in any future output expansion. |
| Branding and packaging | `windows/src/TetherNest.App/Assets/`, `windows/build.ps1`, and `windows/THIRD-PARTY-NOTICES.md`. The selected shared icon concept is option 7, Signal nest. |

## Bluetooth contract with the iPhone Companion

The Windows PC is the GATT central for the normal path. The phone Companion provides the GATT service. During setup the PC discovers and verifies the phone with the Companion's 16-byte code, entered as 32 hexadecimal characters. During ordinary use the app opens the saved phone and keeps the GATT session active while it waits for service and characteristic discovery. Transient Unreachable and empty cached discovery results are handled before the single write.

| Direct GATT item | UUID |
| --- | --- |
| Service | `F2AF0D0A-3A98-4DE4-B108-024EBDD72476` |
| Request, write | `E0ED6277-4C9B-481D-90A9-D9C6373392E4` |
| Receipt, read | `5DF79C78-F8F0-40AE-807E-E1A0AB09B1AE` |

The 20-byte packet contains an 8-byte request identifier and the first 12 bytes of HMAC-SHA-256. The identifier comprises a four-byte big-endian Unix timestamp and four random bytes. The MAC covers a one-byte domain followed by the identifier. Reset request/receipt domains are 1/2. Link-only verification uses domains 3/4 and should leave the hotspot alone. Compare the matching receipt and keep the rule that an uncertain write never automatically sends a second reset or switches transports. A receipt authenticates the phone response and can report scheduling. Windows verifies Wi-Fi association and internet separately.

The older mode is a different service. Windows is the GATT peripheral in that path. See the legacy service/characteristics in `ResetPacket.cs` and the behavior in `BleHost.cs` and `ResetExchange.cs`. Keep it explicit in Advanced, because a legacy radio restart also affects other Bluetooth devices.

## Recreate the setup on the EliteBook

1. Do a clean x64 build and run the tests on physical Intel/AMD hardware. Check that **File / Settings / About**, the tray menu, Back and the startup checkbox look right at the EliteBook's actual display scaling.
2. Ensure the iPhone has the matching Companion prototype from the Mac project and the required Shortcut configuration. Pair Bluetooth on this PC, verify the code in the wizard, and join the iPhone hotspot once in Windows so the saved profile belongs to this machine. Finish saving through the wizard.
3. Keep credentials on the two devices. Do not copy the ZenBook’s DPAPI files, adapter GUIDs, saved profiles, pairing code, registry export, recovery files or diagnostics into Git. Re-create the EliteBook's link and preferred Wi-Fi choices locally.
4. With the phone locked, connect using the tray menu. Record BLE discovery, request receipt, Wi-Fi association, HTTPS result and total elapsed time. Try the already-online case as well. If an attempt fails, use Connection diagnostics and compare its last stage before making another attempt.
5. Enable wake recovery explicitly. Test wake with preferred Wi-Fi present, then with it absent and the iPhone locked. Repeat several sleep/wake cycles and check that a single attempt runs per cycle. Include cancellation and recovery with a nearby but unreachable phone. Validate the desired phone notification appearance/clearing and sleep disconnect separately with the Mac Companion project.
6. Test Ethernet sharing and restoration separately with a cabled client, automatic IP and DNS, and a known-good source. If a VPN affects the result, record its route behavior before making unrelated Windows network changes.

## Next development work

1. Use the EliteBook results to address native x64 hardware, adapter permissions, locked-phone reliability and sleep recovery. Preserve the Cloudflare monitoring behavior.
2. Coordinate Windows onboarding with the corresponding iOS Companion build. Replace the App Store placeholder when there is a verified listing. Test fresh and replacement setup, confirm the supported Shortcut/notification behavior on iOS, and evaluate the pairing QR only once both sides agree on the exchange.
3. Build a standard signed Windows installer for ARM64 and x64, including an explicit startup choice and clean upgrade/uninstall behavior. Keep the original Rev 0.1 and Windows Rev 0.2 beta releases as reference points.
