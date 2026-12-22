using System.Runtime.InteropServices;

namespace AlvisHome;

public sealed partial class RemoteInput
{
    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int X, Y, Data; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] struct Payload { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public Payload Data; }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, ref Input input, int size);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

    /// <summary>Entrega o comando ao Windows.</summary>
    public static void Deliver(int op, int x, int y, int delta)
    {
        if (op == 1) { SetCursorPos(x, y); return; }
        Input input = new();
        if (op == 11)
        {
            foreach (uint way in new[] { 4u, 6u })
            {
                input.Type = 1; input.Data.Key = new() { Scan = (ushort)x, Flags = way };
                SendInput(1, ref input, Marshal.SizeOf<Input>());
            }
            return;
        }
        if (op is 9 or 10)
        {
            input.Type = 1;
            bool extended = x is >= 0x21 and <= 0x28 or 0x2D or 0x2E or 0x5B or 0x5C or 0x6F or 0xA3 or 0xA5;
            input.Data.Key = new() { Key = (ushort)x, Flags = (extended ? 1u : 0u) | (op == 10 ? 2u : 0u) };
        }
        else input.Data.Mouse = new() { Data = delta, Flags = op switch { 2 => 2u, 3 => 4u, 4 => 8u, 5 => 16u, 6 => 32u, 7 => 64u, 8 => 0x800u, _ => 0u } };
        SendInput(1, ref input, Marshal.SizeOf<Input>());
    }
}
