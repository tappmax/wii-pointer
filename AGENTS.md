# WiiPointer

Standalone Windows tray utility owned by Max Tapp. Work only in this repository. Keep Wii Remote Plus and Windows 11 as the primary target.

Build in Release and run the dependency-free tests before committing. Never inject real desktop input in automated tests. Prefer deterministic report fixtures and a fake desktop sink. Treat native HID setup and reconnection as hardware-dependent until verified using HARDWARE.md.

Keep the app unprivileged and local. Do not add telemetry, require an installer, or import code with incompatible licensing. Keep the GitHub repository private until Max explicitly changes that requirement.
