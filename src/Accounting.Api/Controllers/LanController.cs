using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Accounting.Api.Hubs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Accounting.Api.Controllers;

[ApiController]
[Route("api/lan")]
[Authorize]
public sealed class LanController(ILanConnectionTracker tracker) : ControllerBase
{
    [HttpGet("clients")]
    public IActionResult GetOnlineClients()
    {
        IReadOnlyList<ConnectedClientInfo> clients = tracker.GetOnlineClients();
        return Ok(new
        {
            serverMachineName = Environment.MachineName,
            serverLanIps = GetLocalIpv4Addresses(),
            clientCount = clients.Count,
            clients
        });
    }

    private static List<string> GetLocalIpv4Addresses()
    {
        List<string> ips = [];

        foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up ||
                ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            foreach (UnicastIPAddressInformation addr in ni.GetIPProperties().UnicastAddresses)
            {
                if (addr.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(addr.Address))
                {
                    ips.Add(addr.Address.ToString());
                }
            }
        }

        return ips;
    }
}
