# WiiPointer

Use a Wii Remote Plus as a wireless air mouse and media remote on Windows 11. Hold B to move the pointer, then let go to reposition your wrist. The app runs in the system tray and uses MotionPlus, so it needs no sensor bar.

**Hardware validation is pending.** The Windows x64 build and desktop smoke test are verifiable independently of the controller. Pairing, the HID handshake, motion feel, and wake behavior need testing on physical hardware.

## Install and connect

1. Extract the Windows x64 ZIP to a folder you can keep. Run **WiiPointer.exe**. This unsigned build can trigger Windows reputation warnings. Review the source and package provenance before running it.
2. Pair an official Wii Remote Plus through Windows Bluetooth. Open **Settings → Bluetooth & devices → Add device → Bluetooth**, and press the red **SYNC** button inside the battery compartment. Select the Nintendo remote if Windows lists it. If Windows requires a PIN and offers no way to complete pairing, stop and check the troubleshooting section. Pairing behavior varies by controller revision and Bluetooth stack.
3. Close other software using the remote. In WiiPointer, choose **Connect or reconnect**. On a successful connection choose **Calibrate gyroscope**, then set the remote down until calibration finishes.
4. Hold **B**, gently turn your wrist, and adjust sensitivity, smoothing, or dead zone in Settings. Close the window to keep running in the tray. Use the tray menu to pause input or exit.

An original Wii Remote with external MotionPlus is an experimental secondary target. Third-party clones, ARM-native builds, and custom Bluetooth driver stacks are outside this release's test scope.

| Button | Default |
| --- | --- |
| B | Hold to move the cursor |
| A / 1 | Left / right mouse button |
| Up / Down | Scroll, with hold repeat |
| Left / Right | Previous / next track |
| + / − | Volume up / down |
| Home | Play / pause |
| 2 | Toggle a 2× magnifier beside the cursor |

Point at a section of the screen and press **2** to enlarge it. The lens follows
the cursor without taking keyboard focus. Press **2** again or choose **Close
magnifier** from the tray menu to dismiss it. F11 is still available as the
**Fullscreen** binding. The old default for **2** upgrades automatically.

Settings apply immediately. Choose Hold, Toggle, or Always, reassign the activation button, and edit the button bindings. The activation button is reserved in Hold and Toggle modes. Wheel and desktop actions go to Windows using standard input events. Browser fullscreen depends on focus. Media key handling depends on the receiving application and Windows media session. Elevated apps, the lock screen, and secure prompts can reject input.

## Troubleshooting

- **No compatible remote:** Confirm that Windows paired it and that Bluetooth is on. Wake the remote, close other Wii software, and reconnect. Connecting to an already-paired device is separate from pairing. Some remotes require SYNC or Windows intervention after power loss or sleep.
- **MotionPlus initialization fails:** Open **Diagnostics** for model, report status, and connection error. The expected transport is the Windows user-mode HID collection for Nintendo VID 057E and product 0330 or 0306. Hardware requiring a different output path may be incompatible.
- **Pointer drifts:** Recalibrate on a stable surface, then increase the dead zone if needed. Orientation is relative to the remote's axes. Use inversion for preferred wrist direction.
- **Unexpected input:** Pause from the tray. When resuming, release every button once. Unplugging or turning off the remote triggers timeout-based cleanup when Windows does not report removal immediately.
- Settings and size-limited diagnostics are under `%LOCALAPPDATA%\WiiPointer`. The app sends no telemetry.

## Build and test

Windows x64, .NET 8 SDK. The self-contained distribution does not need a separately installed runtime.

```powershell
dotnet build WiiPointer.csproj -c Release
dotnet run --project tests/Tests.csproj -c Release
dotnet publish WiiPointer.csproj -c Release -r win-x64 --self-contained true -o artifacts/win-x64
```

Run `WiiPointer.exe --smoke-test` to start and shut down the actual desktop app without opening a controller or injecting input. See [architecture](ARCHITECTURE.md), [hardware verification](HARDWARE.md), and [third-party notices](THIRD_PARTY_NOTICES.md).

MIT © Max Tapp. Nintendo, Wii, and Wii MotionPlus are trademarks of Nintendo. WiiPointer is an independent project with no Nintendo affiliation or endorsement.
