using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace EdgeBatteryHUD;

internal static class WinHid
{
    private const uint Read = 0x8000_0000, Share = 3, OpenExisting = 3, Overlapped = 0x4000_0000;
    internal sealed record Edge(string Path, LinkKind Link, ushort InputSize, uint[] Nodes);
    private static readonly DevPropKey BatteryKey = new()
    { Format = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Id = 2 };

    internal static List<Edge> FindEdges()
    {
        List<Edge> found = [];
        HidD_GetHidGuid(out var guid);
        var devices = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
        if (devices == new IntPtr(-1) || devices == IntPtr.Zero) return found;
        try
        {
            for (uint i = 0; i < 4096; i++)
            {
                var data = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
                if (!SetupDiEnumDeviceInterfaces(devices, IntPtr.Zero, ref guid, i, ref data)) break;
                var dev = new DevInfo { Size = Marshal.SizeOf<DevInfo>() };
                _ = SetupDiGetDeviceInterfaceDetailW(devices, ref data, IntPtr.Zero, 0, out var need, ref dev);
                if (need < 8 || need > 65536) continue;
                var detail = Marshal.AllocHGlobal((int)need);
                try
                {
                    Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(devices, ref data, detail, need, out _, ref dev))
                        continue;
                    string? path = Marshal.PtrToStringUni(IntPtr.Add(detail, 4));
                    if (string.IsNullOrEmpty(path) || !path.Contains("pid&0df2", StringComparison.OrdinalIgnoreCase)
                        && !path.Contains("pid_0df2", StringComparison.OrdinalIgnoreCase))
                        continue;
                    // Zero desired access queries metadata only. A second handle opens for shared reading only.
                    using var metadata = CreateFileW(path, 0, Share, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                    if (metadata.IsInvalid) continue;
                    var attrs = new Attributes { Size = Marshal.SizeOf<Attributes>() };
                    if (!HidD_GetAttributes(metadata, ref attrs) || attrs.Vendor != 0x054c || attrs.Product != 0x0df2 ||
                        !HidD_GetPreparsedData(metadata, out var pp)) continue;
                    try
                    {
                        if (HidP_GetCaps(pp, out var caps) != 0x00110000 || caps.Page != 1 ||
                            (caps.Usage != 4 && caps.Usage != 5) || caps.Input < 10 || caps.Input > 4096)
                            continue;
                        var (link, nodes) = GetConnection(dev.DevInst);
                        found.Add(new Edge(path, link, caps.Input, nodes));
                    }
                    finally { _ = HidD_FreePreparsedData(pp); }
                }
                finally { Marshal.FreeHGlobal(detail); }
            }
        }
        finally { _ = SetupDiDestroyDeviceInfoList(devices); }
        return found;
    }

    private static (LinkKind, uint[]) GetConnection(uint node)
    {
        List<uint> nodes = [];
        LinkKind link = LinkKind.Unknown;
        for (var i = 0; i < 6; i++)
        {
            nodes.Add(node);
            var id = new StringBuilder(512);
            if (CM_Get_Device_IDW(node, id, id.Capacity, 0) == 0 && link == LinkKind.Unknown)
            {
                var s = id.ToString();
                if (s.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) || s.Contains("HID\\{00001124-", StringComparison.OrdinalIgnoreCase))
                    link = LinkKind.Bluetooth;
                else if (s.StartsWith("USB\\VID_054C", StringComparison.OrdinalIgnoreCase))
                    link = LinkKind.Usb;
            }
            if (CM_Get_Parent(out var parent, node, 0) != 0 || parent == node) break;
            node = parent;
        }
        return (link, nodes.ToArray());
    }

    internal static int? WindowsBattery(Edge device)
    {
        // Bluetooth parent nodes only, never the USB Bluetooth adapter.
        if (device.Link != LinkKind.Bluetooth) return null;
        var buffer = new byte[4];
        foreach (var node in device.Nodes)
        {
            var id = new StringBuilder(512);
            if (CM_Get_Device_IDW(node, id, id.Capacity, 0) != 0) continue;
            var key = id.ToString();
            if (!key.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase) &&
                !key.StartsWith("BTHENUM\\", StringComparison.OrdinalIgnoreCase) &&
                !key.StartsWith("BTHLEDEVICE\\", StringComparison.OrdinalIgnoreCase))
                break;
            var property = BatteryKey;
            uint size = (uint)buffer.Length;
            if (CM_Get_DevNode_PropertyW(node, ref property, out uint kind, buffer, ref size, 0) != 0) continue;
            int v = (kind, size) switch
            {
                (3, 1) => buffer[0], // DEVPROP_TYPE_BYTE
                (7, 4) => BitConverter.ToInt32(buffer), // DEVPROP_TYPE_UINT32
                _ => -1
            };
            if (v is >= 0 and <= 100) return v;
        }
        return null;
    }

    internal static SafeFileHandle OpenRead(Edge e) =>
        CreateFileW(e.Path, Read, Share, IntPtr.Zero, OpenExisting, Overlapped, IntPtr.Zero);

    [StructLayout(LayoutKind.Sequential)] private struct InterfaceData
    { public int Size; public Guid Class; public uint Flags; public UIntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct DevInfo
    { public int Size; public Guid Class; public uint DevInst; public UIntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] private struct Attributes
    { public int Size; public ushort Vendor, Product, Version; }
    [StructLayout(LayoutKind.Sequential)] private struct DevPropKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit, Size = 64)] private struct Caps
    {
        [FieldOffset(0)] public ushort Usage;
        [FieldOffset(2)] public ushort Page;
        [FieldOffset(4)] public ushort Input;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetAttributes(SafeFileHandle file, ref Attributes attributes);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle file, out IntPtr data);
    [DllImport("hid.dll")] [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] private static extern int HidP_GetCaps(IntPtr data, out Caps caps);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, IntPtr enumerator, IntPtr hwnd, uint flags);
    [DllImport("setupapi.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(IntPtr info, IntPtr device, ref Guid guid, uint index, ref InterfaceData data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr info, ref InterfaceData data, IntPtr detail, uint size, out uint needed, ref DevInfo dev);
    [DllImport("setupapi.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr info);
    [DllImport("cfgmgr32.dll")] private static extern uint CM_Get_Parent(out uint parent, uint node, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_IDW(uint node, StringBuilder buffer, int bufferLength, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_DevNode_PropertyW(uint node, ref DevPropKey key, out uint kind, [Out] byte[] buffer, ref uint size, uint flags);
}