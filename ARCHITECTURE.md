# Architecture

- **WindowsHid** enumerates present Windows HID interfaces using SetupAPI and filters by Nintendo VID/PID. A cancellable overlapped stream exchanges fixed-size reports. Discovery retries on a delay and never pairs devices by itself.
- **Protocol** decodes core button bits and six-byte MotionPlus extension frames from mode 0x32. Activation writes 0x55 to A600F0 and 0x04 to A600FE with acknowledgements. Gyro estimates use nominal raw neutral and slow/fast scales. Explicit calibration estimates stationary offset. Factory calibration and accelerometer-derived orientation compensation remain outside the current implementation.
- **Pointer** is pure managed code apart from its injected desktop sink. It validates frames, applies a soft dead zone and time-based exponential smoothing, integrates rate to relative travel, and carries fractional pixels between reports. It tracks held desktop actions and requires a neutral report after input cleanup.
- **WindowsInput** sends mouse and key events via SendInput. It does not bypass UIPI. Burst movement is capped per report and keyboard actions send a down/up pair.
- **Program** owns WPF settings, the tray, single-instance enforcement, settings persistence, bounded logs, and the cancellable connection loop. Runtime state is serialized with a lock, and UI status is refreshed independently from report frequency. Sleep cancels input and wake retries when enabled.

## Transport decision

A small Windows HID adapter avoids driver installation and leaves the hardware-specific report contract easy to replace. WiimoteLib and its forks are useful prior art, but model recognition alone does not establish MotionPlus streaming on this Windows stack. WiimoteHook demonstrates the use case. Touchmote and GlovePIE are older full applications with different deployment and integration assumptions. Wii Mouse Driver was considered as historical pointer prior art; no reusable Windows 11 MotionPlus transport was verified for this project. Dolphin and Wiimote-HIDAPI are protocol and transport references. No upstream implementation was incorporated.

The existing supported .NET 8 SDK was used for this build. A move to .NET 10 should be tested on the physical hardware path and in CI. Ship the portable ZIP before evaluating an installer.
