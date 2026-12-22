namespace AlvisHome;

public sealed partial class RemoteInput
{
    const ulong Shift = 0x20000, Control = 0x40000, Option = 0x80000, Command = 0x100000, Pad = 0x200000, Function = 0x800000;

    // Quem vê manda os códigos de tecla do Windows. A posição da tecla é a mesma; o Mac decide a letra pelo teclado escolhido nele.
    static readonly Dictionary<int, ushort> places = Table();
    static Dictionary<int, ushort> Table()
    {
        var all = new Dictionary<int, ushort>
        {
            [0x08] = 51, [0x09] = 48, [0x0C] = 71, [0x0D] = 36, [0x14] = 57, [0x1B] = 53, [0x20] = 49,
            [0x21] = 116, [0x22] = 121, [0x23] = 119, [0x24] = 115, [0x25] = 123, [0x26] = 126, [0x27] = 124, [0x28] = 125, [0x2C] = 105, [0x2D] = 114, [0x2E] = 117,
            // Ctrl faz o que Command faz no Mac: copiar, colar, desfazer. O Control do Mac fica no Ctrl da direita.
            [0x10] = 56, [0xA0] = 56, [0xA1] = 60, [0x11] = 55, [0xA2] = 55, [0xA3] = 59, [0x12] = 58, [0xA4] = 58, [0xA5] = 61, [0x5B] = 55, [0x5C] = 54, [0x5D] = 110,
            [0x6A] = 67, [0x6B] = 69, [0x6C] = 95, [0x6D] = 78, [0x6E] = 65, [0x6F] = 75, [0x90] = 71,
            [0xBA] = 41, [0xBB] = 24, [0xBC] = 43, [0xBD] = 27, [0xBE] = 47, [0xBF] = 44, [0xC0] = 50, [0xC1] = 94, [0xC2] = 95, [0xDB] = 33, [0xDC] = 42, [0xDD] = 30, [0xDE] = 39, [0xE2] = 10,
        };
        void Row(int first, params ushort[] codes) { for (int i = 0; i < codes.Length; i++) all[first + i] = codes[i]; }
        Row('0', 29, 18, 19, 20, 21, 23, 22, 26, 28, 25);
        Row('A', 0, 11, 8, 2, 14, 3, 5, 4, 34, 38, 40, 37, 46, 45, 31, 35, 12, 15, 1, 17, 32, 9, 13, 7, 16, 6);
        Row(0x60, 82, 83, 84, 85, 86, 87, 88, 89, 91, 92);
        Row(0x70, 122, 120, 99, 118, 96, 97, 98, 100, 101, 109, 103, 111, 105, 107, 113, 106, 64, 79, 80, 90);
        return all;
    }
    internal static ushort? Key(int windows) => places.TryGetValue(windows, out var code) ? code : null;

    static ulong Modifier(ushort key) => key switch { 56 or 60 => Shift, 59 or 62 => Control, 58 or 61 => Option, 54 or 55 => Command, _ => 0 };
    static ulong Extra(ushort key) => key is >= 123 and <= 126 ? Pad | Function : key is 114 or 115 or 116 or 117 or 119 or 121 or >= 96 and <= 122 ? Function : key is >= 65 and <= 92 and not 79 and not 80 and not 90 ? Pad : 0;

    static readonly Lock turn = new();
    static readonly HashSet<ushort> down = [];
    static Apple.Point at, pressedAt;
    static int button = -1, clicks, last = -1; static long pressed; static char half;

    static ulong Held() { ulong all = 0; foreach (var key in down) all |= Modifier(key); return all; }

    static void Post(nint item, ulong flags)
    {
        if (item == 0) return;
        Apple.CGEventSetFlags(item, flags);
        Apple.CGEventPost(0, item);
        Apple.CFRelease(item);
    }

    /// <summary>Entrega o comando ao macOS.</summary>
    public static void Deliver(int op, int x, int y, int delta)
    {
        lock (turn)
        {
            switch (op)
            {
                case 1:
                    at = new() { X = x, Y = y };
                    // Com um botão apertado, o Mac espera ouvir que o mouse está arrastando.
                    Post(Apple.CGEventCreateMouseEvent(Apple.Source, button switch { 0 => 6u, 1 => 7u, 2 => 27u, _ => 5u }, at, (uint)Math.Max(0, button)), Held());
                    break;
                case >= 2 and <= 7: Click((op - 2) / 2, op % 2 == 0); break;
                case 8: Post(Apple.CGEventCreateScrollWheelEvent2(Apple.Source, 0, 1, (int)Math.Round(delta * .5), 0, 0), Held()); break;
                case 9 or 10: Press(x, op == 9); break;
                case 11: Letter((char)x); break;
            }
        }
    }

    static void Click(int which, bool press)
    {
        if (press)
        {
            // O sistema não conta os cliques sozinho: dois seguidos, no mesmo lugar, são um clique duplo.
            long now = Environment.TickCount64;
            bool again = which == last && now - pressed < 500 && Math.Abs(at.X - pressedAt.X) < 5 && Math.Abs(at.Y - pressedAt.Y) < 5;
            (clicks, last, pressed, pressedAt, button) = (again ? clicks + 1 : 1, which, now, at, which);
        }
        uint kind = (which switch { 0 => 1u, 1 => 3u, _ => 25u }) + (press ? 0u : 1u);
        nint item = Apple.CGEventCreateMouseEvent(Apple.Source, kind, at, (uint)which);
        if (item != 0) Apple.CGEventSetIntegerValueField(item, 1, clicks);
        Post(item, Held());
        if (!press && button == which) button = -1;
    }

    static void Press(int windows, bool press)
    {
        if (Key(windows) is not { } key) return;
        bool again = press && !down.Add(key);
        if (!press) down.Remove(key);
        nint item = Apple.CGEventCreateKeyboardEvent(Apple.Source, key, press ? (byte)1 : (byte)0);
        if (item != 0 && again) Apple.CGEventSetIntegerValueField(item, 8, 1);
        Post(item, Held() | Extra(key));
    }

    static unsafe void Letter(char letter)
    {
        // Um emoji chega em duas metades.
        if (char.IsHighSurrogate(letter)) { half = letter; return; }
        var text = stackalloc char[2]; nuint length = 0;
        if (char.IsLowSurrogate(letter)) { if (half == 0) return; text[length++] = half; }
        half = '\0'; text[length++] = letter;
        for (int way = 1; way >= 0; way--)
        {
            nint item = Apple.CGEventCreateKeyboardEvent(Apple.Source, 0, (byte)way);
            if (item != 0) Apple.CGEventKeyboardSetUnicodeString(item, length, text);
            Post(item, 0);
        }
    }
}
