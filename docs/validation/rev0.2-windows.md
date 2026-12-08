# TetherNest Rev 0.2 Windows validation

## Build and test checkpoint

- Built on the Snapdragon ZenBook with .NET SDK 10.0.402 and self-contained .NET Windows Desktop runtime 10.0.13.
- `win-arm64` ran natively and passed **163 checks**. Executable PE machine code `0xAA64`.
- `win-x64` ran under Windows on Arm x64 emulation and passed **163 checks**. Executable PE machine code `0x8664`.
- The checks cover source selection and refresh, nearby Wi-Fi filtering, join, cancel and rollback, shared adapter eligibility and restoration, BLE state and authentication, direct GATT retry bounds, Windows sleep/resume event coalescing, first-run setup and atomic phone replacement, tray actions, settings draft changes, and startup registration logic.
- The release ZIPs contain each portable executable, the project license, launch instructions, and bundled dependency notices. SHA-256 is published alongside the binary downloads.

## ZenBook UI check for the final Settings page

The ARM64 WinForms implementation was exercised without stopping the real TetherNest process or changing its saved data. On a separate Windows desktop, the test used the real main form and Settings events, illustrative network names, and an isolated registry location for Startup saving.

| Scenario | Observed result |
| --- | --- |
| Open Settings | The Settings pane replaced the connection pane in the same main window at the same size. |
| Keyboard Back | The arrow received focus, had an accessible name, and Space returned to Connections. |
| Normal layout | 150% / 144 DPI, 607 × 971 px outer window. Full action labels were visible. |
| Constrained layout | 478 × 401 px outer window. The content scrolled to Advanced and left Back, Save and Cancel visible. |
| Preferred Wi-Fi | 60 profiles occupied the same three-row list height as two profiles. Wheel and End scrolled within the list. |
| Pending changes | Cancelling the Back prompt preserved edits. Declining the save discarded the edits. Accepting the save persisted startup in the isolated registry. The Save button also applied an edit. |
| Tray | Reopening from the tray restored the same Settings page. |
| Diagnostics | Connection diagnostics opened from the Settings page. |

[Settings screenshot with illustrative data](../images/tethernest-rev0.2-settings.png)

## Hardware evidence and limits

- Earlier hands-on tests passed regular Wi-Fi → Windows → Ethernet client and iPhone hotspot → Windows → Ethernet client, including automatic DNS after disconnecting a VPN whose subnet route conflicted with local DNS.
- A clean import of the legacy Shortcut left its Bluetooth trigger disabled. Enabling it once and performing a Windows Bluetooth reconnect triggered it with the test phone locked. This establishes the legacy path on that setup.
- In an earlier Companion development test with the phone locked and Companion in the background, the ZenBook's initial GATT lookup reported Unreachable. Keeping the session open allowed service discovery on retry and an authenticated receipt within 14.26 seconds. Receipt time excludes the full Wi-Fi and internet timing and is a single observation.
- The latest source, the release build checks, and the in-window Settings check establish the Windows checkpoint. Revalidate end-to-end phone connection, repeated wake cycles and diagnosis on the physical EliteBook. Use elapsed time to independently verified internet, and account for preferred Wi-Fi, VPN routing, location consent, iOS permissions and phone lifecycle state.
