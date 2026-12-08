namespace TetherNest;

public sealed record InternetSource(string Key, string Label, Adapter? Adapter, bool IsPhone)
{
    public override string ToString() => Label;
}

public static class InternetSources
{
    public static InternetSource[] Build(Adapter[] adapters, IReadOnlyDictionary<Guid, WifiAssociation?> associations, PhoneSettings? phone, Guid? preferredWifi = null)
    {
        bool phoneConnected = phone != null && associations.GetValueOrDefault(phone.InterfaceId)?.Profile == phone.Profile;
        var wifi = adapters.OrderByDescending(a=>a.Id==preferredWifi).FirstOrDefault(a => a.Wifi && a.Physical && a.Connected && a.Gateway &&
            !(phoneConnected && a.Id == phone!.InterfaceId));
        var phoneAdapter = phoneConnected ? adapters.FirstOrDefault(a=>a.Id==phone!.InterfaceId&&a.Physical&&a.Connected&&a.Gateway) : null;
        var ssid = wifi == null ? null : associations.GetValueOrDefault(wifi.Id)?.Ssid;
        var wifiLabel = wifi == null ? "Wi-Fi · Choose a network"
            : string.IsNullOrWhiteSpace(ssid) ? "Wi-Fi" : $"Wi-Fi · {ssid}";
        var result = new List<InternetSource> {
            new("wifi",wifiLabel,wifi,false),
            new("iphone",phone==null?"iPhone · set up":"iPhone · "+phone.Profile+(phoneAdapter!=null?" · connected":" · not connected"),phoneAdapter,true)
        };
        var ethernet=adapters.Where(a=>a.Physical&&a.Ethernet).GroupBy(a=>a.Id).Select(g=>g.First()).OrderBy(a=>a.Name).ToArray();
        if(ethernet.Length==0) result.Add(new("ethernet","Ethernet · attach an adapter",null,false));
        foreach(var a in ethernet) result.Add(new("ethernet:"+a.Id,"Ethernet"+(ethernet.Length>1?" · "+a.Name:"")+(!a.Connected?" · cable unplugged":a.Gateway?" · connected":" · no internet gateway"),a,false));
        return result.ToArray();
    }
    public static bool CanSharePair(Adapter? source, Adapter? destination) =>
        source is {Physical:true,Connected:true,Gateway:true} && (source.Wifi||source.Ethernet) &&
        destination is {Physical:true,Ethernet:true,Connected:true} && source.Id!=destination.Id;
    public static Adapter[] Destinations(IEnumerable<Adapter> adapters, InternetSource? source, PhoneSettings? phone)
    {
        Guid? excluded=source?.Adapter?.Id ?? (source?.IsPhone==true ? phone?.InterfaceId : null);
        var eligible = adapters.Where(a => a.Physical && a.Ethernet && a.Id != excluded && !a.Gateway)
            .GroupBy(a => a.Id).Select(g => g.First()).OrderByDescending(a => a.Connected).ThenBy(a => a.Name).ToArray();
        return eligible.Select(a =>
        {
            string port = eligible.Length > 1 ? $" · {a.Name}" : "";
            string cable = a.Connected ? "Cable connected" : "Plug in a cable";
            return a with { ChoiceLabel = $"Ethernet{port} · {cable}" };
        }).ToArray();
    }
    public static void Refresh(ComboBox box, InternetSource[] choices)
    {
        if (box.DroppedDown)
            return;

        string? key = (box.SelectedItem as InternetSource)?.Key;
        int index = Array.FindIndex(choices, choice => choice.Key == key);
        if (index < 0 || choices[index].Adapter is not { Connected: true, Gateway: true })
        {
            int connected = Array.FindIndex(choices, choice => choice.Adapter is { Connected: true, Gateway: true });
            if (connected >= 0)
                index = connected;
        }
        if (index < 0 && choices.Length > 0)
            index = 0;

        if (box.Items.Cast<InternetSource>().SequenceEqual(choices))
        {
            // An explicit choice can change independently of the list of Windows connections.
            if (box.SelectedIndex != index)
                box.SelectedIndex = index;
            return;
        }

        box.BeginUpdate();
        try
        {
            box.Items.Clear();
            box.Items.AddRange(choices);
            box.SelectedIndex = index;
        }
        finally
        {
            box.EndUpdate();
        }
    }
}
