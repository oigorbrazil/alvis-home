using System.Diagnostics;
using System.Reflection;

namespace AlvisHome.Tests;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
#if !WINDOWS
        Images.Stand = OperatingSystem.IsWindows() ? PaintedScreen.Jpeg : null;
#endif
        TaskScheduler.UnobservedTaskException += (_, e) => Console.WriteLine("  tarefa sem dono: " + e.Exception.InnerException);
        if (args is ["--telas", var folder, ..]) return Shots.Run(folder);
#if !WINDOWS
        if (args is ["--janelas", var real, ..]) return Whole.Real(real);
#endif
        if (args is ["--programa", var file, ..]) return Whole.Run(file).GetAwaiter().GetResult();
#if WINDOWS
        if (args is ["--janelas", var real, ..]) return Real.Run(real);
        if (args is ["--android", var shots, ..]) return Emulator.Run(shots).GetAwaiter().GetResult();
#endif
        var wanted = args.FirstOrDefault(a => !a.StartsWith("--")) ?? "";
        var tests = typeof(Program).Assembly.GetTypes().Where(t => t.Name.EndsWith("Tests")).OrderBy(t => t.Name)
            .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(m => m.ReturnType == typeof(Task) && m.GetParameters().Length == 0 && !m.Name.Contains('<')).Select(m => (Name: t.Name[..^5] + "." + m.Name, Run: m)))
            .Where(t => t.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)).ToArray();
        int bad = 0;
        foreach (var (name, run) in tests)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                var task = Task.Run(() => (Task)run.Invoke(null, null)!);
                if (!task.Wait(TimeSpan.FromSeconds(120))) throw new TimeoutException("passou de 120 s");
                Console.WriteLine($"ok    {name} ({clock.ElapsedMilliseconds} ms)");
            }
            catch (Exception e)
            {
                bad++;
                var why = e is AggregateException all ? all.InnerException! : e; if (why is System.Reflection.TargetInvocationException { InnerException: { } inner }) why = inner;
                Console.WriteLine($"FALHA {name}: {why.Message}\n{string.Join('\n', (why.StackTrace ?? "").Split('\n').Take(6))}");
            }
        }
        GC.Collect(); GC.WaitForPendingFinalizers();
        Console.WriteLine($"{tests.Length - bad} de {tests.Length} passaram");
        return bad == 0 && tests.Length > 0 ? 0 : 1;
    }
}
