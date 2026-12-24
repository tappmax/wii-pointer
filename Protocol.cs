using System;

namespace WiiPointer;

public static class Protocol
{
    public static byte[] Write(byte register, byte value)
    {
        var report = new byte[22];
        report[0] = 0x16; report[1] = 4; report[2] = 0xA6;
        report[4] = register; report[5] = 1; report[6] = value;
        return report;
    }

    public static bool TrySample(ReadOnlySpan<byte> report, out Sample sample)
    {
        sample = default;
        if (report.Length < 9 || report[0] != 0x32) return false;
        var g = report.Slice(3, 6);
        if ((g[5] & 2) == 0 || (g[5] & 1) != 0) return false;
        Button buttons = (Button)(((report[2] << 8) | report[1]) & 0x9F1F);
        double yaw = Rate(g[0], g[3], (g[3] & 2) != 0);
        double roll = Rate(g[1], g[4], (g[4] & 2) != 0);
        double pitch = Rate(g[2], g[5], (g[3] & 1) != 0);
        sample = new(buttons, -yaw, pitch, roll);
        return true;
    }

    private static double Rate(byte low, byte high, bool slow) =>
        ((low | ((high & 0xFC) << 6)) - 8192) / (slow ? 20.0 : 4.4);
}
