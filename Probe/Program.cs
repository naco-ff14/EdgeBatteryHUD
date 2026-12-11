using System.Buffers.Binary;
using EdgeBatteryHUD;

static void Need(bool condition, string check)
{
    if (!condition) throw new InvalidOperationException(check);
}

static byte[] Bt(byte battery)
{
    byte[] data = new byte[78];
    data[0] = 0x31;
    data[54] = battery;
    BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(74), BatteryPacket.InputCrc(data.AsSpan(0, 74)));
    return data;
}

if (args.Contains("--probe"))
{
    using var monitor = new BatteryMonitor();
    monitor.SetActive(true);
    BatteryView? prior = null;
    for (int i = 0; i < 30; i++)
    {
        var s = monitor.Current;
        if (s != prior) Console.WriteLine($"{s.State} {s.Link} {s.Percent} {s.Power} Windows={s.Windows}");
        prior = s;
        if (s.State == ReadingState.Known) return 0;
        await Task.Delay(300);
    }
    return 0;
}

int n;
PowerState p;
Need(BatteryPacket.TryRead(Bt(0x06), LinkKind.Bluetooth, out n, out p) && n == 60 && p == PowerState.Battery, "BT 60");
Need(BatteryPacket.TryRead(Bt(0x12), LinkKind.Bluetooth, out n, out p) && n == 20 && p == PowerState.Charging, "BT charge");
Need(BatteryPacket.TryRead(Bt(0x20), LinkKind.Bluetooth, out n, out p) && n == 100 && p == PowerState.Full, "full");
Need(BatteryPacket.TryRead(Bt(0x00), LinkKind.Bluetooth, out n, out p) && n == 0, "empty vs unknown");
var corrupted = Bt(0x06);
corrupted[12] ^= 1;
Need(!BatteryPacket.TryRead(corrupted, LinkKind.Bluetooth, out _, out _), "bad BT CRC");
Need(!BatteryPacket.TryRead(Bt(0xab), LinkKind.Bluetooth, out _, out _), "invalid state");
Need(!BatteryPacket.TryRead(Bt(0x04).AsSpan(0, 77), LinkKind.Bluetooth, out _, out _), "truncated");
var usb = new byte[64]; usb[0] = 1; usb[53] = 5;
Need(BatteryPacket.TryRead(usb, LinkKind.Usb, out n, out p) && n == 50, "USB 50");
Need(!BatteryPacket.TryRead(usb, LinkKind.Bluetooth, out _, out _), "BT basic no spoofed zero");
Need(!BatteryPacket.TryRead(usb, LinkKind.Unknown, out _, out _), "unknown link no USB assumption");
Need(BatteryPacket.InputCrc("123456789"u8) == ReferenceCrc("123456789"u8), "independent CRC");
Console.WriteLine("11 packet checks passed.");
return 0;

static uint ReferenceCrc(ReadOnlySpan<byte> input)
{
    var bytes = new byte[input.Length + 1]; bytes[0] = 0xa1; input.CopyTo(bytes.AsSpan(1));
    uint crc = 0xffffffff;
    for (int i = 0; i < bytes.Length; i++)
    {
        crc ^= bytes[i];
        for (var bit = 0; bit < 8; bit++)
            crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320);
    }
    return ~crc;
}