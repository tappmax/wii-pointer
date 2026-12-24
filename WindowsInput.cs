using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WiiPointer;

internal sealed class WindowsInput(System.Action toggleMagnifier) : IDesktop
{
    public void Move(int x, int y) => Send(new Input { Data = new Data { Mouse = new Mouse { X=x, Y=y, Flags=1 } } });
    public void Act(Action action, bool down)
    {
        if (action == Action.Magnifier)
        {
            if (down) toggleMagnifier();
            return;
        }
        uint flag = action switch
        {
            Action.LeftClick => down ? 2u : 4u,
            Action.RightClick => down ? 8u : 16u,
            Action.ScrollUp or Action.ScrollDown => 0x800,
            _ => 0
        };
        if (flag != 0)
        {
            Send(new Input { Data = new Data { Mouse = new Mouse
            {
                Flags = flag, Wheel = action == Action.ScrollDown ? -120 : action == Action.ScrollUp ? 120 : 0
            } } });
            return;
        }
        ushort key = action switch
        {
            Action.Previous => 0xB1, Action.Next => 0xB0, Action.PlayPause => 0xB3,
            Action.VolumeUp => 0xAF, Action.VolumeDown => 0xAE, Action.Fullscreen => 0x7A, _ => 0
        };
        if (key != 0 && down)
        {
            var pressed = new Input { Type=1, Data = new Data { Key = new Key { Code=key } } };
            var released = pressed;
            released.Data.Key.Flags = 2;
            uint sent = SendInput(2, new[] { pressed, released }, Marshal.SizeOf<Input>());
            if (sent == 1) Send(released);
            else if (sent == 0) throw new Win32Exception("Windows rejected desktop input.");
        }
    }
    private static void Send(Input input)
    {
        if (SendInput(1, new[] { input }, Marshal.SizeOf<Input>()) == 0)
            throw new Win32Exception("Windows rejected desktop input.");
    }
    [StructLayout(LayoutKind.Sequential)] private struct Input { public uint Type; public Data Data; }
    [StructLayout(LayoutKind.Explicit)] private struct Data
    {
        [FieldOffset(0)] public Mouse Mouse;
        [FieldOffset(0)] public Key Key;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Mouse { public int X,Y,Wheel; public uint Flags,Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] private struct Key { public ushort Code,Scan; public uint Flags,Time; public nint Extra; }
    [DllImport("user32.dll", SetLastError=true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
}
