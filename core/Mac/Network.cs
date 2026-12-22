using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace AlvisHome;

static partial class Network
{
    [GeneratedRegex(@" at ([0-9a-f]{1,2}(?::[0-9a-f]{1,2}){5}) ", RegexOptions.IgnoreCase)]
    private static partial Regex Found();

    /// <summary>O endereço físico do roteador, que o Mac já conhece de quando usou a rede.</summary>
    static byte[]? Hardware(IPAddress gateway)
    {
        if (!OperatingSystem.IsMacOS()) return null;
        try
        {
            using var arp = Process.Start(new ProcessStartInfo("/usr/sbin/arp", ["-n", gateway.ToString()]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
            var reading = arp.StandardOutput.ReadToEndAsync();
            if (!arp.WaitForExit(2000)) { arp.Kill(); return null; }
            return Physical(reading.GetAwaiter().GetResult());
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException) { return null; }
    }

    /// <summary>O `arp` escreve cada parte sem o zero da esquerda.</summary>
    internal static byte[]? Physical(string answer) => Found().Match(answer) is { Success: true } match
        ? [.. match.Groups[1].Value.Split(':').Select(part => byte.Parse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture))] : null;
}
