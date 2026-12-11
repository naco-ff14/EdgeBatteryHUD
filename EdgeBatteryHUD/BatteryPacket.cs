using System.Buffers.Binary;

namespace EdgeBatteryHUD;

internal enum LinkKind { Unknown, Bluetooth, Usb }
internal enum ReadingState { Idle, NotFound, Unavailable, Waiting, Known }
internal enum PowerState { Unknown, Battery, Charging, Full }
internal sealed record BatteryView(ReadingState State, LinkKind Link = LinkKind.Unknown, int Percent = -1,
    PowerState Power = PowerState.Unknown, bool Windows = false);

internal static class BatteryPacket
{
    // Sony 054c:0df2. Do not parse Bluetooth basic 01 frames as USB: Windows may pad them.
    // Format reference: linux/drivers/hid/hid-playstation.c (Sony), USB 64 / BT 78.
    internal static bool TryRead(ReadOnlySpan<byte> frame, LinkKind link, out int percent, out PowerState power)
    {
        percent = -1;
        power = PowerState.Unknown;
        byte field;
        if (frame.Length >= 78 && frame[0] == 0x31 && link != LinkKind.Usb)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(frame[74..78]) != InputCrc(frame[..74])) return false;
            field = frame[54];
        }
        else if (frame.Length >= 64 && frame[0] == 0x01 && link == LinkKind.Usb)
        {
            field = frame[53];
        }
        else return false;

        var level = field & 0x0f;
        var state = field >> 4;
        if (state == 2) { percent = 100; power = PowerState.Full; return true; }
        if (level > 10 || state > 1) return false;
        percent = level * 10; // Lower edge of the firmware's coarse band.
        power = state == 1 ? PowerState.Charging : PowerState.Battery;
        return true;
    }

    private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i =>
    {
        uint n = (uint)i;
        for (int bit = 0; bit < 8; bit++) n = (n >> 1) ^ ((n & 1) != 0 ? 0xedb88320u : 0);
        return n;
    }).ToArray();

    internal static uint InputCrc(ReadOnlySpan<byte> content)
    {
        uint crc = uint.MaxValue;
        crc = (crc >> 8) ^ Table[(crc ^ 0xa1) & 255];
        foreach (var b in content) crc = (crc >> 8) ^ Table[(crc ^ b) & 255];
        return ~crc;
    }
}