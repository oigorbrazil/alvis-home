using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AlvisHome;

/// <summary>Uma espera precisa. A comum do Windows só acorda a cada 15,6 ms, o que derruba 60 quadros por segundo para 30.</summary>
sealed class Pace : IDisposable
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeWaitHandle CreateWaitableTimerExW(nint security, nint name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetWaitableTimer(SafeWaitHandle timer, in long due, int period, nint done, nint context, bool resume);

    readonly EventWaitHandle bell = new(false, EventResetMode.AutoReset);

    internal Pace()
    {
        var timer = CreateWaitableTimerExW(0, 0, 2, 0x1F0003);
        // O Windows 10 anterior à versão 1803 não tem o relógio preciso.
        if (timer.IsInvalid) timer = CreateWaitableTimerExW(0, 0, 0, 0x1F0003);
        if (timer.IsInvalid) throw new Win32Exception();
        bell.SafeWaitHandle.Dispose();
        bell.SafeWaitHandle = timer;
    }

    internal void Wait(double milliseconds, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if (milliseconds < .3) return;
        long due = -(long)(milliseconds * 10_000);
        if (!SetWaitableTimer(bell.SafeWaitHandle, due, 0, 0, 0, false)) throw new Win32Exception();
        WaitHandle.WaitAny([bell, stop.WaitHandle]);
        stop.ThrowIfCancellationRequested();
    }

    public void Dispose() => bell.Dispose();
}
