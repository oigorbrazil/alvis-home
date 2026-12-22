using System.Buffers.Binary;
using System.Drawing;
using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>
/// Mouse e teclado de quem vê, só em uma sessão com essa permissão. Os códigos são os do Alvis:
/// 0 solta tudo, 1 move, 2 a 7 botões, 8 roda, 9 e 10 teclas. O 11 é do Home: uma letra pronta, que o celular manda
/// sem depender do teclado configurado neste PC.
/// </summary>
public sealed class RemoteInput(Action<int, int, int, int> emit)
{
    readonly HashSet<byte> keys = [], buttons = [];

    public void Release()
    {
        foreach (var key in keys) emit(10, key, 0, 0);
        foreach (var button in buttons) emit(button + 1, 0, 0, 0);
        keys.Clear();
        buttons.Clear();
    }

    public void Accept(ReadOnlySpan<byte> packet, Rectangle bounds)
    {
        if (packet.Length == 0) return;
        byte op = packet[0];
        if (op == 0) { Release(); return; }
        if (op is 9 or 10 && packet.Length == 2)
        {
            byte key = packet[1];
            if (key is < 8 or 255) return;
            if (op == 9) keys.Add(key); else if (!keys.Remove(key)) return;
            emit(op, key, 0, 0);
            return;
        }
        if (op == 11 && packet.Length == 3)
        {
            int letter = BinaryPrimitives.ReadUInt16LittleEndian(packet[1..]);
            if (letter >= 32 && letter != 127) emit(11, letter, 0, 0);
            return;
        }
        if (op is < 1 or > 8 || packet.Length != (op == 8 ? 7 : 5) || bounds.Width <= 0 || bounds.Height <= 0) return;
        int Along(int at, int start, int size) => start + (int)Math.Round(at * (size - 1) / 65535d);
        int x = Along(BinaryPrimitives.ReadUInt16LittleEndian(packet[1..]), bounds.Left, bounds.Width), y = Along(BinaryPrimitives.ReadUInt16LittleEndian(packet[3..]), bounds.Top, bounds.Height);
        if (op is 2 or 4 or 6) buttons.Add(op);
        if (op is 3 or 5 or 7 && !buttons.Remove((byte)(op - 1))) return;
        emit(1, x, y, 0);
        if (op != 1) emit(op, 0, 0, op == 8 ? Math.Clamp((int)BinaryPrimitives.ReadInt16LittleEndian(packet[5..]), -1200, 1200) : 0);
    }

    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int X, Y, Data; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct KeyInput { public ushort Key, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] struct Payload { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public Payload Data; }
    [DllImport("user32.dll")] static extern uint SendInput(uint count, ref Input input, int size);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);

    /// <summary>Entrega o comando ao Windows.</summary>
    public static void Windows(int op, int x, int y, int delta)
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

    /// <summary>Um ponto da imagem (0 a 1) no formato que <see cref="Accept"/> lê.</summary>
    public static byte[] Pointer(int op, double x, double y, int delta = 0)
    {
        var data = new byte[op == 8 ? 7 : 5];
        data[0] = (byte)op;
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(1), (ushort)Math.Round(Math.Clamp(x, 0, 1) * 65535));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(3), (ushort)Math.Round(Math.Clamp(y, 0, 1) * 65535));
        if (op == 8) BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(5), (short)Math.Clamp(delta, -1200, 1200));
        return data;
    }
}
