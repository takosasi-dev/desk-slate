// この PC の LAN の IPv4 アドレス(端末で「アドレスを手で入れる」時に見せる物)。読むだけで、外へは何も送らない。
// つながっていない時の自動の割り当て(169.254)は出さない。仮想のアダプター(SystemMetrics.IsPhysical と同じ見分け方)は、本物の口にアドレスが無い時だけ出す。
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace DeskSlate.Platform;

public static class LanAddresses
{
    public static IReadOnlyList<string> Read()
    {
        try
        {
            return Pick(NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Select(n => (n, n.GetIPProperties()))
                .SelectMany(x => x.Item2.UnicastAddresses.Select(a => (x.n.NetworkInterfaceType, x.n.Description, x.Item2.GatewayAddresses.Count > 0, a.Address))));
        }
        catch (NetworkInformationException)
        {
            return []; // アダプターの一覧を読めない
        }
    }

    /// <summary>
    /// 出す物だけを、既定のゲートウェイのある物(ふだん使っている口)から順に。
    /// Hyper-V の外部スイッチを作った PC では、アドレスが仮想の口に移る。本物の口に 1 つも無ければ、ゲートウェイのある仮想の口を代わりに出す。
    /// </summary>
    internal static IReadOnlyList<string> Pick(IEnumerable<(NetworkInterfaceType Type, string Description, bool HasGateway, IPAddress Address)> found)
    {
        var usable = found.Where(f => f.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(f.Address) && f.Address.GetAddressBytes() is not [169, 254, ..]).ToList();
        var physical = usable.Where(f => SystemMetrics.IsPhysical(f.Type, f.Description)).OrderByDescending(f => f.HasGateway).ToList();
        return [.. (physical.Count > 0 ? physical : usable.Where(f => f.HasGateway)).Select(f => f.Address.ToString()).Distinct()];
    }
}
