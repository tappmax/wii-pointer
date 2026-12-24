# Physical verification checklist

Record Windows version, official remote model/PID, and Bluetooth adapter. Do not record Bluetooth addresses or device paths in shared logs.

- [ ] Pair by SYNC on a Windows 11 machine with a standard Bluetooth adapter. Confirm the model is shown and MotionPlus streams with no additional driver or sensor bar.
- [ ] Calibrate stationary, then force a moving calibration failure. Verify pointer and button output are suppressed during both.
- [ ] Test yaw, pitch, both inversions, couch/bed grip, slow movement and fast sweeps. Check hold, toggle and always modes for jumps or drift.
- [ ] Drag with A held. Disconnect by removing batteries and confirm that the mouse button releases within the timeout. Repeat while pausing, remapping, exiting and on sleep.
- [ ] Exercise media, volume, F11 and scrolling in real applications. Test two mappings assigned to the same mouse button.
- [ ] Test reconnect after controller sleep, Bluetooth off/on and Windows suspend/resume. Record which cases require SYNC or Windows pairing.
- [ ] Test a second official Plus revision where possible. Test original Wii Remote with external MotionPlus separately and label results accordingly.
- [ ] Check high DPI, keyboard navigation, high contrast, tray close and startup. Confirm another instance does not inject input.

No physical controller compatibility or input feel was verified during implementation.
