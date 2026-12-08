# TetherNest for Windows

TetherNest helps a Windows 11 laptop choose an internet connection, reconnect to an iPhone hotspot, and share internet through Ethernet. Rev 0.2 is a development beta.

## Download and open

1. Quit any running TetherNest from its tray menu using **Exit**. Closing the window hides it in Rev 0.2. Opening another copy while it is running normally brings the existing copy forward.
2. Download the ZIP from the [Rev 0.2 prerelease](https://github.com/jo3see/lan-share/releases/tag/tethernest-v0.2.0-beta.1). Choose **win-x64** for 64-bit Intel or AMD Windows, or **win-arm64** for Windows on Arm. See **Settings → System → About → System type** in Windows if unsure.
3. Extract the ZIP to a folder you intend to keep, then open **TetherNest.exe**. The unsigned, portable build includes the .NET runtime. Startup registration is optional.
4. Look for **File / Settings / About** across the top. **Settings** should replace the connection pane in the same window, with a Back arrow beside the heading.

Use **Open TetherNest** in the tray to show the window, **Connect** to request the configured iPhone hotspot, and **Exit** to quit. In Settings, enable **Start TetherNest when I sign in** and click **Save** if you want it to start with Windows. If you move the executable after enabling startup, disable and save the option from the new location, then enable and save it again to register the new path.

## Pick an internet source

- **Wi-Fi** opens a list of nearby networks, including available networks Windows has never joined. For a saved network, TetherNest joins the selected Windows profile. For a new network, complete the initial connection in Windows Wi-Fi settings, then refresh in TetherNest. TetherNest uses the saved Windows profile and never asks for its password. Depending on Windows version and privacy settings, the scan may require permission to access location.
- **iPhone** requests the configured hotspot. Tray **Connect** and **Use iPhone hotspot** in the main window are also available. An already working hotspot can be verified without sending another reset. During an attempt, use **Cancel**. If an attempt fails and is safe to retry, use **Retry**.
- **Ethernet** shows physical ports, their link status and whether the port has an internet gateway. TetherNest verifies the selected upstream interface. Windows still controls its default routes.

TetherNest reuses the selected source for sharing. Selecting a source and starting a sharing session are separate actions.

## Set up the iPhone once for each PC

For the normal PC-initiated Bluetooth LE path, install a **compatible TetherNest Companion prototype** on the iPhone through its development or test distribution. This repository release includes the Windows app. The Windows wizard’s Companion install step is a placeholder until there is a verified App Store listing.

1. On Windows, open **Settings → Link your iPhone**. The setup wizard can also appear the first time TetherNest opens on an unconfigured Windows account.
2. Pair the PC and iPhone through Windows Bluetooth, open Companion during setup, and enter the Companion pairing code into the wizard. **Verify and continue** checks that Windows can reach and authenticate the phone over Bluetooth LE without requesting a hotspot reset.
3. Follow the Shortcut instructions for the installed Companion build. The wizard includes the existing Shortcut QR and instructions. Use the matching phone-side automation for the Companion build. Join the iPhone hotspot once from Windows so Windows saves its Wi-Fi profile.
4. Select and save the hotspot in the wizard. Check **Current hotspot** on the Settings page. Test **Connect** with the iPhone locked and the PC out of range of Wi-Fi you rely on for the test.
5. For automatic recovery, optionally enable **Automatically recover internet on wake**, check preferred Wi-Fi networks, and click **Save**. TetherNest checks preferred Wi-Fi before requesting iPhone fallback after wake.

Use **Settings → Advanced → Connection diagnostics** to distinguish Bluetooth discovery and receipt timing from Wi-Fi association and internet verification. A reset receipt means the phone scheduled the action. **Internet verified** means the laptop completed its own internet probe.

The older Windows GATT listener and Bluetooth restart are available from **Bluetooth troubleshooting**. The radio restart can temporarily disconnect other Bluetooth accessories and depends on the [legacy Shortcut setup](../docs/setup/iphone-setup.md). Use the normal Companion path for day-to-day Rev 0.2 testing.

## Share through Ethernet

Connect a physical Ethernet adapter and cable to the client. The destination should start with automatic IP and DNS and no independent gateway. Choose **Internet Source** and **Share Internet to**, then click **Start sharing** and approve administrator access when asked. Verify a website from the client. The source can be Wi-Fi, iPhone hotspot, or a distinct Ethernet port. The shipping Windows sharing destination is Ethernet.

**Stop sharing** restores settings owned by the session. An exactly matching pre-existing Windows sharing session can be observed and left running. Conflicting or externally changed settings require review. If restoration is pending, use **Restore settings** and keep the recovery files until the session is resolved.

## Status and privacy

- **Cloudflare latency** is the PC’s ICMP round trip to 1.1.1.1. A short delay follows each probe. Monitoring continues while TetherNest is in the tray and the laptop is awake. Your VPN or current Windows route can affect it. It can help keep a hotspot active in some conditions.
- **Internet verified** uses HTTPS to `https://www.gstatic.com/generate_204` with an IPv4 socket bound to the chosen interface. Endpoint blocking can affect the result. The Ethernet client needs its own connectivity test.
- **Shared Internet traffic** is the sharing adapter’s received plus sent bytes for the session. It can include local traffic.
- Windows preferences and recovery data are stored under %LOCALAPPDATA%\TetherNest. The new link bundle is protected for the current Windows user and should be created on each PC. The elevated sharing journal is under %ProgramData%\TetherNest. Keep these files and diagnostic dumps out of the source tree and out of public issues.
- A VPN routing conflict interrupted DNS in an earlier hardware test. Use Connection diagnostics to investigate the route before changing network settings.

## Build from source

Install the .NET 10 SDK on Windows. From the repository root, choose the architecture you want.

~~~powershell
.\windows\build.ps1 -RuntimeIdentifier win-x64 -SelfContained -OutputDirectory .\windows\out-dev-x64
.\windows\build.ps1 -RuntimeIdentifier win-arm64 -SelfContained -OutputDirectory .\windows\out-dev-arm64
~~~

Run the test executable for your architecture from an interactive Windows session.

~~~powershell
.\windows\tests\TetherNest.Tests\bin\Release\net10.0-windows10.0.19041.0\win-x64\TetherNest.Tests.exe
~~~

The no-argument run exercises the simulated and nonmutating checks. The optional `--phone-inspect` mode reads local network and Bluetooth state and makes a test HTTPS request. Run it locally before sharing a redacted summary. The optional PNG argument uses a normal widget instance and its normal startup path, so use an isolated test session if a phone or recovery record is configured.

See the [development handoff](../docs/windows-development-handoff.md) for implementation entry points and the hardware test order.
