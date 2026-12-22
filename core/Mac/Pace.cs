namespace AlvisHome;

/// <summary>Uma espera entre quadros. A do macOS já é precisa.</summary>
sealed class Pace : IDisposable
{
    internal void Wait(double milliseconds, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if (milliseconds >= .5) stop.WaitHandle.WaitOne((int)Math.Round(milliseconds));
        stop.ThrowIfCancellationRequested();
    }
    public void Dispose() { }
}
