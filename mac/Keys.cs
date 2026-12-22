using Avalonia.Input;

namespace AlvisHome;

/// <summary>
/// O teclado do Mac nos códigos que os outros aparelhos entendem. Letras e números vão como teclas; o resto do que
/// se escreve vai pronto, porque o teclado do outro lado pode ser de outro idioma.
/// </summary>
sealed class RemoteKeys(Action<byte[]> send)
{
    const byte Ctrl = 0xA2, Alt = 0xA4;
    readonly HashSet<byte> held = []; bool option, optionSent, composing;

    static byte Code(Key key) => key switch
    {
        >= Key.A and <= Key.Z => (byte)('A' + (key - Key.A)), >= Key.D0 and <= Key.D9 => (byte)('0' + (key - Key.D0)),
        >= Key.F1 and <= Key.F24 => (byte)(0x70 + (key - Key.F1)), >= Key.NumPad0 and <= Key.NumPad9 => (byte)(0x60 + (key - Key.NumPad0)),
        Key.Multiply => 0x6A, Key.Add => 0x6B, Key.Subtract => 0x6D, Key.Decimal => 0x6E, Key.Divide => 0x6F,
        Key.Back => 0x08, Key.Tab => 0x09, Key.Enter => 0x0D, Key.Space => 0x20, Key.CapsLock => 0x14, Key.PageUp => 0x21, Key.PageDown => 0x22, Key.End => 0x23, Key.Home => 0x24,
        Key.Left => 0x25, Key.Up => 0x26, Key.Right => 0x27, Key.Down => 0x28, Key.Insert or Key.Help => 0x2D, Key.Delete => 0x2E, Key.Apps => 0x5D,
        Key.LeftShift => 0xA0, Key.RightShift => 0xA1, Key.LWin or Key.RWin => Ctrl, Key.LeftCtrl or Key.RightCtrl => 0xA3, Key.LeftAlt or Key.RightAlt => Alt,
        Key.OemSemicolon => 0xBA, Key.OemPlus => 0xBB, Key.OemComma => 0xBC, Key.OemMinus => 0xBD, Key.OemPeriod => 0xBE, Key.OemQuestion => 0xBF, Key.OemTilde => 0xC0,
        Key.OemOpenBrackets => 0xDB, Key.OemPipe => 0xDC, Key.OemCloseBrackets => 0xDD, Key.OemQuotes => 0xDE, Key.OemBackslash => 0xE2,
        _ => 0,
    };
    static bool Modifier(byte code) => code is >= 0xA0 and <= 0xA5;
    // O teclado numérico fica de fora: com ele, a tecla e o que se escreve são a mesma coisa nos dois lados.
    static bool Writes(byte code) => code is 0 or >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'Z' or >= 0xBA;

    void Send(bool down, byte code) => send([(byte)(down ? 9 : 10), code]);

    /// <summary>Uma tecla desceu. Falso quando ela ainda vai virar letra, como um acento.</summary>
    internal bool Down(Key key, KeyModifiers with, string? symbol)
    {
        byte code = Code(key);
        // Option escreve ç e outros sinais no Mac. Alt só vai ao outro lado junto de uma tecla que não escreve.
        if (code == Alt) { option = true; return true; }
        if (Modifier(code)) { if (held.Add(code)) Send(true, code); return true; }
        bool command = (with & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;
        if (!command && Writes(code))
        {
            if (composing) return false;
            // Um acento sozinho não escreve nada: ele espera a próxima letra.
            if (string.IsNullOrEmpty(symbol)) { composing = true; return false; }
            bool shift = (with & KeyModifiers.Shift) != 0;
            string plain = code is >= (byte)'A' and <= (byte)'Z' ? ((char)(shift ? code : code + 32)).ToString() : code is >= (byte)'0' and <= (byte)'9' && !shift ? ((char)code).ToString() : "";
            if (option || symbol != plain) { Write(symbol); return true; }
        }
        composing = false;
        if (code == 0) return true;
        if (option && !optionSent) { optionSent = true; Send(true, Alt); }
        Send(true, code);
        // Com Command apertado, o macOS não avisa quando a outra tecla sobe.
        if ((with & KeyModifiers.Meta) != 0) Send(false, code); else held.Add(code);
        return true;
    }

    internal void Up(Key key)
    {
        byte code = Code(key);
        if (code == Alt) { if (optionSent) Send(false, Alt); option = optionSent = false; return; }
        if (code != 0 && held.Remove(code)) Send(false, code);
    }

    internal void Write(string? text)
    {
        composing = false;
        foreach (char c in text ?? "") if (c >= 32 && c != 127) send([11, (byte)c, (byte)(c >> 8)]);
    }

    internal void Clear() { held.Clear(); option = optionSent = composing = false; }
}
