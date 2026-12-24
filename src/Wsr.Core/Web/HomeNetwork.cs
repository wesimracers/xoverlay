using System.Net;
using System.Net.NetworkInformation;
using Wsr.Core.Util;

namespace Wsr.Core.Web;

/// <summary>Finds the address under which a phone at home reaches this PC.</summary>
public static class HomeNetwork
{
    /// <summary>Null when this PC is in no home network, or cannot tell. Takes a few milliseconds: not on the race thread or the window thread.</summary>
    public static IPAddress? Address()
    {
        try
        {
            return Best(NetworkInterface.GetAllNetworkInterfaces());
        }
        catch (NetworkInformationException error)
        {
            Log.Error("looking for the home network", error);
            return null;
        }
    }

    private static IPAddress? Best(NetworkInterface[] cards)
    {
        IPAddress? best = null;
        var most = 0;
        foreach (var card in cards)
        {
            if (card.OperationalStatus != OperationalStatus.Up) continue;
            var network = card.GetIPProperties();
            // Virtual machines and VPNs bring cards of their own. Only the real network has a router.
            var score = 1 + (network.GatewayAddresses.Any(router => IsPrivate(router.Address)) ? 2 : 0) + (card.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 ? 1 : 0);
            foreach (var own in network.UnicastAddresses)
                if (score > most && IsPrivate(own.Address)) (best, most) = (own.Address, score);
        }
        return best;
    }

    /// <summary>Addresses that routers give out at home. They cannot be reached from the internet.</summary>
    public static bool IsPrivate(IPAddress address) => address.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];
}
