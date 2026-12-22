using System.Net;
using System.Runtime.InteropServices;

namespace AlvisHome;

static partial class Network
{
    static byte[]? Hardware(IPAddress gateway)
    {
        var mac = new byte[8]; int length = mac.Length;
        return SendARP(BitConverter.ToUInt32(gateway.GetAddressBytes()), 0, mac, ref length) != 0 || length < 6 ? null : mac[..length];
    }

    [LibraryImport("iphlpapi")]
    private static partial int SendARP(uint destination, uint source, [Out] byte[] mac, ref int length);
}
