using System.Text;
namespace TetherNest;
public sealed record VisibleWifi(Guid InterfaceId,string SsidKey,string Name,string? Profile,int Signal,bool Secure,bool Connected,bool Connectable)
{
    public string Key => InterfaceId+"|"+SsidKey+"|"+Secure;
    public override string ToString()=>Name;
    public static VisibleWifi[] Sort(IEnumerable<VisibleWifi> networks) => networks.GroupBy(n=>n.Key)
        .Select(g=>g.OrderByDescending(n=>n.Connected).ThenByDescending(n=>n.Profile!=null).ThenByDescending(n=>n.Signal).First())
        .OrderByDescending(n=>n.Connected).ThenByDescending(n=>n.Signal).ThenBy(n=>n.Name,StringComparer.OrdinalIgnoreCase).ToArray();
}
