using System.Diagnostics;
namespace TetherNest;

public sealed class WifiPickerForm : Form
{
    private readonly ListBox networks = new();
    private readonly Label message = new();
    private readonly Button connect = new RoundedButton(), refresh = new RoundedButton();
    private readonly CancellationTokenSource lifetime = new();
    private readonly Func<Task<bool>> prepareWindows;
    private readonly Func<CancellationToken,Task<VisibleWifi[]>> scan;
    private bool scanning;
    public WifiProfile? SelectedProfile {get;private set;}
    public WifiPickerForm(Func<Task<bool>> prepareWindows, Func<CancellationToken,Task<VisibleWifi[]>>? scan = null)
    {
        this.prepareWindows=prepareWindows;
        this.scan=scan ?? ScanNetworks;
        SuspendLayout(); AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Segoe UI",10);Text="TetherNest - Wi-Fi networks";
        BackColor=Color.FromArgb(18,25,36);ForeColor=Color.FromArgb(235,241,247);
        ClientSize=new Size(540,460);MinimumSize=new Size(500,420);
        StartPosition=FormStartPosition.CenterParent;MinimizeBox=MaximizeBox=false;
        var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(20),ColumnCount=1,RowCount=4};
        layout.ColumnStyles.Add(new(SizeType.Percent,100));
        layout.RowStyles.Add(new(SizeType.AutoSize));layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent,100));layout.RowStyles.Add(new(SizeType.Absolute,64));Controls.Add(layout);
        layout.Controls.Add(new Label {Text="Available Wi-Fi networks",AutoSize=true,Font=new Font("Segoe UI Semibold",16),Margin=new Padding(0,0,0,12)},0,0);
        message.AutoSize=true;message.ForeColor=Color.FromArgb(158,174,192);message.Margin=new Padding(0,0,0,14);layout.Controls.Add(message,0,1);
        layout.SizeChanged+=(_,_)=>message.MaximumSize=new Size(Math.Max(100,layout.ClientSize.Width-layout.Padding.Horizontal),0);
        networks.Dock=DockStyle.Fill;networks.IntegralHeight=false;networks.BorderStyle=BorderStyle.None;
        networks.BackColor=Color.FromArgb(25,35,49);networks.ForeColor=ForeColor;networks.DrawMode=DrawMode.OwnerDrawFixed;
        networks.DrawItem+=DrawNetwork;networks.SelectedIndexChanged+=(_,_)=>UpdateAction();layout.Controls.Add(networks,0,2);
        var actions=new TableLayoutPanel {Dock=DockStyle.Fill,AutoSize=false,ColumnCount=3,Margin=new Padding(0,16,0,0)};
        actions.ColumnStyles.Add(new(SizeType.Percent,26));actions.ColumnStyles.Add(new(SizeType.Percent,26));actions.ColumnStyles.Add(new(SizeType.Percent,48));
        var cancel=new RoundedButton {Text="Cancel",DialogResult=DialogResult.Cancel};
        refresh.Text="Refresh";connect.Text="Connect";
        int index=0;
        foreach(var button in new Button[]{refresh,cancel,connect}) {
            button.Dock=DockStyle.Fill;button.AutoSize=false;button.MinimumSize=new Size(0,44);button.Padding=new Padding(12,8,12,8);
            button.ForeColor=ForeColor;button.BackColor=button==connect?Color.FromArgb(28,105,182):Color.FromArgb(39,57,77);
            button.Margin=new Padding(index==0?0:6,0,0,0);actions.Controls.Add(button,index++,0);
        }
        layout.Controls.Add(actions,0,3);AcceptButton=connect;CancelButton=cancel;
        refresh.Click+=async(_,_)=>await RefreshNetworks();connect.Click+=async(_,_)=>await Choose();
        Shown+=async(_,_)=>{networks.ItemHeight=(int)Math.Ceiling(58*DeviceDpi/96d);await RefreshNetworks();};
        FormClosed+=(_,_)=>lifetime.Cancel();ResumeLayout(true);UpdateAction();
    }
    private static async Task<VisibleWifi[]> ScanNetworks(CancellationToken token) => await Task.Run(async()=> {
        using var wifi=new WifiNative();wifi.RequestScan();
        // WlanScan is asynchronous; Windows documents a four-second scan timeout.
        await Task.Delay(TimeSpan.FromSeconds(4),token);
        token.ThrowIfCancellationRequested();return wifi.Available();
    },token);
    private async Task RefreshNetworks()
    {
        if(scanning)return;scanning=true;refresh.Enabled=false;connect.Enabled=false;message.Text="Looking for nearby networks…";
        string? key=(networks.SelectedItem as VisibleWifi)?.Key;
        try {
            var found=await scan(lifetime.Token);
            if(IsDisposed)return;
            networks.BeginUpdate();try{networks.Items.Clear();networks.Items.AddRange(found);
                if(found.Length>0){int index=Array.FindIndex(found,n=>n.Key==key);networks.SelectedIndex=index>=0?index:0;}}
            finally{networks.EndUpdate();}
            message.Text=found.Length==0?"No nearby networks found. Turn Wi-Fi on, move closer, and refresh.":
                "Choose a network. New networks are set up securely in Windows.";
        }catch(OperationCanceledException)when(lifetime.IsCancellationRequested){}
        catch(Exception e){if(!IsDisposed){networks.Items.Clear();message.Text=e.Message;}}
        finally{if(!IsDisposed){scanning=false;refresh.Enabled=true;UpdateAction();}}
    }
    private void UpdateAction()
    {
        var selected=networks.SelectedItem as VisibleWifi;
        connect.Text=selected?.Profile!=null&&selected.Connectable?"Connect":"Open in Windows";
        connect.AccessibleName=connect.Text;connect.Enabled=!scanning&&selected!=null;
    }
    private async Task Choose()
    {
        if(scanning||networks.SelectedItem is not VisibleWifi selected)return;
        if(selected.Profile!=null&&selected.Connectable) {SelectedProfile=new(selected.InterfaceId,selected.Profile);DialogResult=DialogResult.OK;return;}
        connect.Enabled=false;
        try {
            if(!await prepareWindows()){message.Text="Sharing must be stopped and restored before connecting in Windows.";return;}
            Process.Start(new ProcessStartInfo("ms-settings:network-wifi"){UseShellExecute=true});
            message.Text="In Windows, open available networks and connect to “"+selected.Name+"”. Then return here, Refresh, and select Connect.";
        }catch(Exception e){message.Text=e.Message;}
        finally{if(!IsDisposed)UpdateAction();}
    }
    private void DrawNetwork(object? sender,DrawItemEventArgs e)
    {
        if(e.Index<0)return;var item=(VisibleWifi)networks.Items[e.Index];
        using var brush=new SolidBrush((e.State&DrawItemState.Selected)!=0?Color.FromArgb(39,70,100):networks.BackColor);e.Graphics.FillRectangle(brush,e.Bounds);
        int pad=(int)(10*DeviceDpi/96d);int line=e.Bounds.Height/2;
        var bounds=new Rectangle(e.Bounds.Left+pad,e.Bounds.Top+4,e.Bounds.Width-pad*2,line);
        TextRenderer.DrawText(e.Graphics,item.Name,Font,bounds,ForeColor,TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        bounds.Y+=line;bounds.Height=line-4;
        string description=$"{item.Signal}% signal · {(item.Secure?"Secured":"Open")}"+(item.Connected?" · Connected":item.Profile!=null?" · Saved":" · New network");
        TextRenderer.DrawText(e.Graphics,description,Font,bounds,Color.FromArgb(170,190,210),TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        e.DrawFocusRectangle();
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);int dark=1;_=DwmSetWindowAttribute(Handle,20,ref dark,4);}
    protected override void Dispose(bool disposing){if(disposing){lifetime.Cancel();}base.Dispose(disposing);}
}
