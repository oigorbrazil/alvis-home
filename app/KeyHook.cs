using System.Runtime.InteropServices;

namespace AlvisHome;

/// <summary>
/// Vê as teclas antes do Windows, para todas irem ao aparelho que está na tela, inclusive Win, Alt+Tab e Ctrl+Esc. Vão todas por
/// aqui para chegarem na ordem em que foram apertadas. Existe só enquanto a janela dele está em uso. Fica em uma linha própria: se a janela demorar em um quadro, o teclado do PC não espera.
/// Ctrl+Alt+Del e Win+L continuam sendo deste PC, porque o Windows não os entrega a ninguém.
/// </summary>
sealed class KeyHook : IDisposable
{
    delegate nint Heard(int code, nint kind, nint data);
    delegate void Switched(nint hook, uint what, nint window, int item, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern nint SetWinEventHook(uint first, uint last, nint module, Switched heard, uint process, uint thread, uint how);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [StructLayout(LayoutKind.Sequential)] struct Stroke { public int Key, Scan, Flags, Time; public nint More; }
    [StructLayout(LayoutKind.Sequential)] struct Message { public nint Window; public uint Kind; public nint A, B; public uint Time; public int X, Y; }
    [DllImport("user32.dll", SetLastError = true)] static extern nint SetWindowsHookExW(int kind, Heard heard, nint module, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] static extern nint CallNextHookEx(nint hook, int code, nint kind, nint data);
    [DllImport("user32.dll")] static extern int GetMessageW(out Message message, nint window, uint first, uint last);
    [DllImport("user32.dll")] static extern bool PeekMessageW(out Message message, nint window, uint first, uint last, uint how);
    [DllImport("user32.dll")] static extern bool PostThreadMessageW(uint thread, uint kind, nint a, nint b);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandleW(string? name);

    readonly HashSet<int> down = []; readonly Heard heard; readonly Switched switched; uint thread;

    /// <summary><paramref name="take"/> recebe a tecla e se ela desceu, e diz se ficou com ela.</summary>
    internal KeyHook(Func<int, bool, bool> take)
    {
        heard = (code, kind, data) =>
        {
            if (code == 0)
            {
                var stroke = Marshal.PtrToStructure<Stroke>(data); bool press = (stroke.Flags & 0x80) == 0;
                // Quem desceu para lá também sobe lá.
                if (press ? Kept(stroke.Key) && take(stroke.Key, true) && (down.Add(stroke.Key) || true) : down.Remove(stroke.Key) && (take(stroke.Key, false) || true)) return 1;
            }
            return CallNextHookEx(0, code, kind, data);
        };
        // Em Ctrl+Alt+Del e Win+L, quem vê as teclas subirem é a tela do Windows; aqui elas sobem agora.
        switched = (_, _, _, _, _, _, _) => { foreach (int key in down) take(key, false); down.Clear(); };
        using var ready = new ManualResetEventSlim();
        new Thread(() =>
        {
            // Olhar a fila faz o Windows criá-la; sem ela, o pedido para parar se perderia.
            thread = GetCurrentThreadId(); PeekMessageW(out _, 0, 0, 0, 0);
            nint hook = SetWindowsHookExW(13, heard, GetModuleHandleW(null), 0);
            Working = hook != 0; ready.Set();
            if (hook == 0) return;
            nint other = SetWinEventHook(0x20, 0x20, 0, switched, 0, 0, 0);
            while (GetMessageW(out _, 0, 0, 0) > 0) { }
            UnhookWindowsHookEx(hook); if (other != 0) UnhookWinEvent(other); GC.KeepAlive(this);
        }) { IsBackground = true, Name = "alvis-teclas", Priority = ThreadPriority.Highest }.Start();
        ready.Wait(1000);
    }

    internal bool Working { get; private set; }

    /// <summary>Ficam neste PC: F11 (tela cheia), o volume e o Num Lock, que decide aqui o que o teclado numérico escreve.</summary>
    internal static bool Kept(int key) => key is >= 8 and < 255 and not (0x7A or 0x90 or 0xE7 or (>= 0xAD and <= 0xAF));

    public void Dispose() => PostThreadMessageW(thread, 0x12, 0, 0);
}
