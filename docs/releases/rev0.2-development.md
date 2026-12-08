# Rev 0.2 development history

These notes describe successive intermediate builds. See the [published Rev 0.2 checkpoint](tethernest-v0.2.0-beta.1.md) for current behavior and the [development handoff](../windows-development-handoff.md) for the complete Windows map.


The window closes to the notification area. Double-click the tray icon or use Open TetherNest to return; File > Exit or the tray Exit command fully quits. A second launch reopens the existing instance.

Cloudflare latency monitoring stays active while the app runs, including when its window is hidden. Stopping sharing does not stop monitoring. It cannot send pings while Windows sleeps. One user's locked-iPhone idle test kept the hotspot available; this is not a guarantee for all devices.

About text: TetherNest - Rev 0.2 - Development Beta.

Validation: ARM64 and x64 builds (x64 under emulation), 69 checks per architecture including close-to-tray, ongoing ping, tray reopen and explicit exit. Selected icon #7 (signal nest) is embedded in the executable, window and notification area, with sizes from 16 to 256 pixels. The current distribution remains portable; no installer or sign-in registration has been added in this change.

Internet Source now contains a persistent iPhone choice, including when disconnected. Only SelectionChangeCommitted starts the existing phone connection workflow; automatic refresh, initial selection and wake do not. Cancel is visible during connection; Retry appears after cancellation, failure or incomplete setup. Bluetooth recovery remains available. An owned sharing session is stopped/restored before the requested phone connection; unrelated/pre-existing sharing is never disabled automatically. This change does not add saved ordinary-Wi-Fi network switching.

Validation for source selection: ARM64 and emulated x64 builds passed 78 checks each, including persistent phone choice, no duplicate phone/adapter, programmatic-selection safety, Cancel and Retry visibility, and tray monitoring. No live Bluetooth cycle was initiated during verification; the user-operated dropdown connection test remains pending.

Multi-source update: persistent Wi-Fi, iPhone and Ethernet choices. Wi-Fi opens a saved-network picker and joins without cycling Bluetooth. Failed/cancelled joins attempt to restore the prior network without overwriting external changes. Ethernet is verified using an HTTPS socket constrained to its interface; Windows route metrics and VPNs are left unchanged, so this does not force all laptop applications onto Ethernet. Start sharing verifies the selected source before invoking the helper. Ethernet upstream can share to another physical Ethernet adapter; destinations exclude the source and existing gateways. Wi-Fi output remains unsupported and is labeled in the UI.

Validation: 92 checks on ARM64 and x64 under emulation; both self-contained builds have zero warnings/errors. Tests cover persistent source choices, multi-radio selection, Ethernet pair validation, destination filtering, Wi-Fi verification/rollback/cancellation, refresh safety and tray monitoring. Live switching between Wi-Fi and iPhone is ready for user testing. Ethernet upstream needs a physical router-fed test and is not hardware-certified by these logic checks.

Nearby Wi-Fi picker: dark theme, rounded DPI-sized action buttons, signal/security/connected/saved labels, Refresh with selection preservation. Windows WlanScan and WlanGetAvailableNetworkList (flags 0) replace the saved-profile-only list; absent remembered networks are excluded. New networks open Windows Wi-Fi settings for initial connection, then Refresh retrieves the actual saved profile for TetherNest. No passwords are read or stored by the app. Any owned sharing is restored before the Windows setup handoff; unrelated sharing blocks that handoff.

Validation: 100 checks on each architecture, plus one native WLAN parsing check on ARM64 (101). Live scan saw 7 nearby networks, 5 without saved profiles; names are not recorded here. Themed preview and button text fit were checked at current display scaling. No live connection was changed. First-time network credential setup through Windows remains user-operated and has not been end-to-end hardware tested.

API references: https://learn.microsoft.com/en-us/windows/win32/api/wlanapi/nf-wlanapi-wlangetavailablenetworklist and https://learn.microsoft.com/en-us/windows/win32/api/wlanapi/nf-wlanapi-wlanscan . Windows Settings URI: https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings .


## Settings and Companion onboarding follow-ups

- Once the official Companion App Store listing is available, add its verified URL and install QR to the first wizard screen. This screen can continue with an existing Companion installation. The Shortcut link and QR belong to the separate hotspot setup step.
- Design and test the short-lived pairing QR in both apps after the matching iPhone scanner and exchange are implemented. The current Windows wizard uses the existing authenticated Companion code and Bluetooth verification.
- Walk through the wizard on a clean Windows user and iPhone installation before revising the Shortcut instructions.
