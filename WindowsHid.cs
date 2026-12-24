using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace WiiPointer;

internal static class WindowsHid
{
    internal record Device(string Path, string Model);
    public static bool HasBluetoothRadio()
    {
        int size = sizeof(int);
        nint search = BluetoothFindFirstRadio(ref size, out var radio);
        if (search == 0)
        {
            radio?.Dispose();
            return false;
        }
        using (radio)
        {
            BluetoothFindRadioClose(search);
            return !radio.IsInvalid;
        }
    }
    public static List<Device> Find()
    {
        HidD_GetHidGuid(out var guid);
        nint set = SetupDiGetClassDevs(ref guid, 0, 0, 0x12);
        if (set == -1) throw new Win32Exception();
        var result = new List<Device>();
        try
        {
            for (uint index = 0; ; index++)
            {
                var data = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(set, 0, ref guid, index, ref data))
                {
                    if (Marshal.GetLastWin32Error() == 259) break;
                    throw new Win32Exception();
                }
                SetupDiGetDeviceInterfaceDetail(set, ref data, 0, 0, out int size, 0);
                if (size < 8) continue;
                nint buffer = Marshal.AllocHGlobal(size);
                try
                {
                    Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetail(set, ref data, buffer, size, out _, 0)) continue;
                    string path = Marshal.PtrToStringUni(buffer + 4)!;
                    using var handle = Open(path, 0, 0);
                    var attributes = new Attributes { Size = Marshal.SizeOf<Attributes>() };
                    if (!handle.IsInvalid && HidD_GetAttributes(handle, ref attributes) &&
                        attributes.Vendor == 0x057e && attributes.Product is 0x0306 or 0x0330)
                        result.Add(new(path, attributes.Product == 0x0330 ? "Wii Remote Plus (0330)" : "Wii Remote (0306)"));
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            return result;
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    private static SafeFileHandle Open(string path, uint access, uint flags) =>
        CreateFile(path, access, 3, 0, 3, flags, 0);

    public static async Task Read(Device device, System.Action initializing, System.Action<Sample, int?> onSample, CancellationToken stop)
    {
        using var handle = Open(device.Path, 0xC0000000, 0x40000000);
        if (handle.IsInvalid) throw new Win32Exception();
        using var stream = new FileStream(handle, FileAccess.ReadWrite, 1, true);
        initializing();
        byte[] report = new byte[22];
        async Task Receive(int timeoutMs = 2000)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(timeoutMs);
            try
            {
                if (await stream.ReadAsync(report, timeout.Token).ConfigureAwait(false) != report.Length)
                    throw new IOException("The remote returned an incomplete HID report.");
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            {
                throw new IOException("The remote stopped sending HID reports.");
            }
        }
        async Task Send(byte[] bytes)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try { await stream.WriteAsync(bytes, timeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
            { throw new IOException("The remote did not accept an output report."); }
        }
        async Task Configure(byte[] bytes)
        {
            await Send(bytes);
            for (int i = 0; i < 50; i++)
            {
                await Receive();
                if (report[0] != 0x22 || report[3] != bytes[0]) continue;
                if (report[4] != 0) throw new IOException($"Remote declined MotionPlus write A6{bytes[3]:X2}{bytes[4]:X2} (error {report[4]:X2}).");
                return;
            }
            throw new IOException($"No acknowledgement for command {bytes[0]:X2}.");
        }

        async Task<bool> IsMotionPlusMapped()
        {
            byte[] read = new byte[22];
            read[0] = 0x17;
            read[1] = 0x04;
            read[2] = 0xA4;
            read[4] = 0xFA;
            read[6] = 6;
            await Send(read);
            for (int i = 0; i < 50; i++)
            {
                await Receive();
                if (report[0] != 0x21 || report[4] != 0 || report[5] != 0xFA) continue;
                return (report[3] & 0x0F) == 0 && (report[3] >> 4) >= 5 &&
                    report[8] == 0xA4 && report[10] == 0x04 && report[11] == 0x05;
            }
            return false;
        }

        try
        {
            await Configure(Protocol.Write(0xf0, 0x55));
            await Configure(Protocol.Write(0xfe, 0x04));
        }
        catch (IOException initializationError)
        {
            bool mapped;
            try { mapped = await IsMotionPlusMapped(); }
            catch (IOException) { throw new IOException(initializationError.Message, initializationError); }
            if (!mapped) throw;
        }
        byte[] status = new byte[22]; status[0] = 0x15;
        await Send(status);
        byte[] mode = new byte[22]; mode[0] = 0x12; mode[1] = 0x04; mode[2] = 0x32;
        await Send(mode);

        int? battery = null;
        bool streaming = false;
        var lastGyro = System.Diagnostics.Stopwatch.StartNew();
        while (!stop.IsCancellationRequested)
        {
            await Receive(streaming ? 450 : 2000);
            if (report[0] == 0x20) battery = Math.Clamp(report[6] * 100 / 0xc8, 0, 100);
            if (Protocol.TrySample(report, out var sample))
            {
                if (!streaming)
                {
                    byte[] led = new byte[22];
                    led[0] = 0x11;
                    led[1] = 0x10;
                    await Send(led);
                }
                streaming = true;
                lastGyro.Restart();
                onSample(sample, battery);
            }
            else if (lastGyro.Elapsed.TotalSeconds > 2)
                throw new IOException("MotionPlus did not provide valid gyroscope data.");
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct InterfaceData { public int Size; public Guid Class; public int Flags; public nint Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct Attributes { public int Size; public ushort Vendor, Product, Version; }
    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("bthprops.cpl", SetLastError=true)]
    private static extern nint BluetoothFindFirstRadio(ref int parameters, out SafeFileHandle radio);
    [DllImport("bthprops.cpl")]
    private static extern bool BluetoothFindRadioClose(nint search);
    [DllImport("hid.dll")][return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetAttributes(SafeFileHandle device, ref Attributes attributes);
    [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern nint SetupDiGetClassDevs(ref Guid guid, nint enumerator, nint parent, uint flags);
    [DllImport("setupapi.dll", SetLastError=true)]
    private static extern bool SetupDiEnumDeviceInterfaces(nint set, nint device, ref Guid guid, uint index, ref InterfaceData data);
    [DllImport("setupapi.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(nint set, ref InterfaceData data, nint detail, int size, out int required, nint device);
    [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(nint set);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);
}
