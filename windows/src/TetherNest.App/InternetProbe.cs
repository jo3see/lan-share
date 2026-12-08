using System.Net;
using System.Net.Sockets;
namespace TetherNest;
public static class InternetProbe
{
    public static async Task<bool> Verify(Guid interfaceId,CancellationToken token,TimeSpan? timeout=null)
    {
        // Bind HTTPS sockets to this Wi-Fi interface's address. Do not certify a VPN/other adapter's internet.
        var adapter=NetworkInventory.Find(interfaceId);
        var local=adapter.GetIPProperties().UnicastAddresses.FirstOrDefault(a=>a.Address.AddressFamily==AddressFamily.InterNetwork&&!a.Address.ToString().StartsWith("169.254."))?.Address;
        if(local==null)return false;
        using var handler=new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,ConnectCallback=async(context,ct)=>{
            var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
            try{socket.SetSocketOption(SocketOptionLevel.IP,(SocketOptionName)31 /* Windows IP_UNICAST_IF */,IPAddress.HostToNetworkOrder(adapter.GetIPProperties().GetIPv4Properties().Index));socket.Bind(new IPEndPoint(local,0));await socket.ConnectAsync(context.DnsEndPoint,ct);return new NetworkStream(socket,true);}catch{socket.Dispose();throw;}
        }};
        using var client=new HttpClient(handler){Timeout=timeout??TimeSpan.FromSeconds(10)};
        try{using var response=await client.GetAsync("https://www.gstatic.com/generate_204",token);
            return response.StatusCode==HttpStatusCode.NoContent;
        }catch(OperationCanceledException)when(!token.IsCancellationRequested){return false;}catch(HttpRequestException){return false;}
    }
}
