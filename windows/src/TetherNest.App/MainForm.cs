using System.ComponentModel;
using System.Net.NetworkInformation;
using Microsoft.Win32;
using TetherNest.Core;

namespace TetherNest;
public sealed partial class MainForm : Form
{
    private readonly Panel contentHost = new() { Dock = DockStyle.Fill };
    private readonly Panel connectionPane = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly Button useHotspot = new RoundedButton();
    private readonly Button phoneAction = new RoundedButton();

    private CancellationTokenSource? phoneCancellation;
    private PhoneSettings? phoneSettings = PhoneSettings.Load();
    private string phoneProgress = "";
    private bool phoneRetry, selectingSource;
    private WifiProfile? retryWifi;
    private string? retrySourceKey;
    private (string Identity, string Message)? verifiedConnection;
    private readonly Label destinationHint = new();
    private readonly Label companionStatus = new();
    private string? SourceIdentity => SelectedAdapter is Adapter adapter
        ? ConnectionIdentity(adapter.Id, adapter.Wifi ? wifiAssociations.GetValueOrDefault(adapter.Id)?.Profile : adapter.Addresses)
        : null;

    private static string ConnectionIdentity(Guid adapterId, string? profileOrAddress) =>
        $"{adapterId}|{profileOrAddress}";
    private Adapter? SelectedAdapter => (source.SelectedItem as InternetSource)?.Adapter;
    private readonly Dictionary<Guid, WifiAssociation?> wifiAssociations = new();
    private readonly ComboBox source = new(), cable = new();
    private readonly Label status = new(), latency = new(), trafficLabel = new();
    private readonly Button start = new RoundedButton(), stop = new RoundedButton();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 3000 };
    private BrokerClient? broker;
    private CancellationTokenSource? probe;
    private SessionTraffic traffic = new();
    private Guid? sessionDestination;
    private Adapter[] adapters = [];
    private string state = "idle", lastMessage = "";
    private bool busy, refreshing, closing, exitRequested;
    private readonly NotifyIcon tray = new();
    private readonly ContextMenuStrip trayMenu;
    private readonly Color muted = Color.FromArgb(158,174,192);
    public bool IsIdle => state == "idle" && phoneCancellation == null;
    public bool SharingReady => start.Enabled;
    public int SourceChoiceCount => source.Items.Count;
    public string StatusText => status.Text;

    public MainForm(bool enableCompanion = true)
    {
        SuspendLayout();
        Text = "TetherNest";
        using (var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("TetherNest.AppIcon.ico")
            ?? throw new InvalidOperationException("Application icon is missing.")) {
            using var loadedIcon = new Icon(iconStream);
            Icon = (Icon)loadedIcon.Clone();
        }
        BackColor = Color.FromArgb(18,25,36);
        ForeColor = Color.FromArgb(235,241,247);
        Font = new Font("Segoe UI", 10);
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(390, 610);
        MinimumSize = new Size(390, 590);
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(contentHost);
        contentHost.Controls.Add(connectionPane);
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
            ColumnCount = 1, Padding = new Padding(20), BackColor = BackColor };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        connectionPane.Controls.Add(layout);
        void Add(Control control) { control.Margin = new Padding(0,0,0,10); layout.Controls.Add(control); }
        Label TextLabel(string text, float size = 10) => new() { Text = text, AutoSize = true,
            Font = new Font("Segoe UI",size), ForeColor = muted, BackColor = Color.Transparent };
        var title = TextLabel("TetherNest", 20);
        title.ForeColor = ForeColor; title.Font = new Font("Segoe UI Semibold",20);
        Add(title);
        Add(TextLabel("Internet Source"));
        ConfigurePicker(source); Add(source);
        Style(useHotspot, HotspotFeedback.UseHotspotAction, Color.FromArgb(28,105,182));
        useHotspot.Height = 34;
        useHotspot.Click += OnManualCompanionConnect;
        Add(useHotspot);

        Style(phoneAction,"Retry",Color.FromArgb(28,105,182)); phoneAction.Visible=false; Add(phoneAction);
        Add(TextLabel("Share Internet to"));
        ConfigurePicker(cable); Add(cable);
        destinationHint.AutoSize=true; destinationHint.ForeColor=muted;
        destinationHint.Font=new Font("Segoe UI",8);
        destinationHint.MaximumSize = new Size(330, 0);
        destinationHint.Visible = false;
        Add(destinationHint);

        var card = new RoundedCard { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(14), BackColor = Color.FromArgb(25,35,49) };
        var metrics = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 1, BackColor = card.BackColor };
        metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); card.Controls.Add(metrics);
        status.AutoSize = true; status.Margin = new Padding(0,0,0,8);
        status.ForeColor = Color.FromArgb(103,220,170);
        metrics.Controls.Add(status);
        companionStatus.AutoSize = true;
        companionStatus.Margin = status.Margin;
        companionStatus.ForeColor = muted;
        companionStatus.Visible = false;
        metrics.Controls.Add(companionStatus);
        metrics.SizeChanged += (_, _) =>
        {
            var maximum = new Size(Math.Max(100, metrics.ClientSize.Width), 0);
            status.MaximumSize = maximum;
            companionStatus.MaximumSize = maximum;
        };
        latency.AutoSize = true; latency.Font = new Font("Segoe UI Semibold",28); latency.Text = "—";
        latency.Margin = Padding.Empty; metrics.Controls.Add(latency);
        var caption = TextLabel("Cloudflare latency · 1.1.1.1",8);
        caption.Margin = new Padding(0,0,0,10); metrics.Controls.Add(caption);
        trafficLabel.AutoSize = true; trafficLabel.Font = new Font("Segoe UI",9);
        trafficLabel.ForeColor = muted; trafficLabel.Text = "Shared Internet traffic: —";
        metrics.Controls.Add(trafficLabel);
        Add(card);
        var actions = new TableLayoutPanel { Dock = DockStyle.Top, Height = 44, ColumnCount = 2 };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        Style(start,"Start sharing",Color.FromArgb(28,105,182));
        Style(stop,"Stop sharing",Color.FromArgb(55,68,84));
        start.Margin = new Padding(0,0,5,0); stop.Margin = new Padding(5,0,0,0);
        actions.Controls.Add(start,0,0); actions.Controls.Add(stop,1,0); Add(actions);
        var bottom = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, WrapContents = true };
        var pin = new CheckBox { Text = "Keep on top", AutoSize = true, Margin = new Padding(0,4,16,0) };
        pin.CheckedChanged += (_,_) => TopMost = pin.Checked;
        bottom.Controls.Add(pin); Add(bottom);
        var menu = new MenuStrip { BackColor = Color.FromArgb(25,35,49), ForeColor = ForeColor };
        var fileMenu = new ToolStripMenuItem("&File");
        fileMenu.DropDownItems.Add("E&xit", null, (_,_) => RequestExit());
        var settingsMenu = new ToolStripMenuItem("&Settings");
        settingsMenu.Click += (_, _) => ConfigureSettings();
        var aboutMenu = new ToolStripMenuItem("&About");
        aboutMenu.Click += (_,_) => MessageBox.Show(this,
            "TetherNest - Rev 0.2\n\nFirst public beta release\nDeveloped by Joseph See",
            "About TetherNest", MessageBoxButtons.OK, MessageBoxIcon.Information);
         menu.Items.AddRange([fileMenu, settingsMenu, aboutMenu]);
        foreach (var parent in new[] { fileMenu }) {
            parent.DropDown.BackColor = menu.BackColor;
            parent.DropDown.ForeColor = ForeColor;
            foreach (ToolStripItem item in parent.DropDownItems) {
                item.BackColor = menu.BackColor; item.ForeColor = ForeColor;
            }
        }
        MainMenuStrip = menu; Controls.Add(menu);
        source.SelectedIndexChanged += (_,_) => { RefreshDestinations(); UpdateControls(); };
        cable.SelectedIndexChanged += (_,_) => UpdateControls();
        // Only a committed user choice starts a connection; refresh/initial selection never does.
        source.SelectionChangeCommitted += async (_,_) => await SelectSource();
        phoneAction.Click += async (_,_) => {
            if(phoneCancellation != null) phoneCancellation.Cancel();
            else await SelectSource(true);
        };
        start.Click += async (_,_) => await StartSharing();
        stop.Click += async (_,_) => await StopSharing();
        trayMenu = SettingsNavigation.CreateTray(OnManualCompanionConnect, ShowFromTray, RequestExit);
         tray.Text = "TetherNest";
        tray.Icon = Icon ?? SystemIcons.Application;
        tray.ContextMenuStrip = trayMenu;
        tray.DoubleClick += (_,_) => ShowFromTray();
        tray.Visible = true;
        Shown += async (_, _) =>
        {
            if (enableCompanion)
            {
                InitializeCompanion();
                StartPowerNotifications();
            }
            await RefreshStatus();
            if (IsDisposed || exitRequested)
                return;
            StartProbe();
            timer.Start();
            if (enableCompanion && FirstRunSetup.ShouldOffer())
                await ConfigureIPhoneLink(firstRun: true);

        };
        timer.Tick += async (_,_) => await RefreshStatus();
        FormClosing += OnClosing;
        UpdateControls();
        ResumeLayout(true);
    }
    private static void ConfigurePicker(ComboBox box)
    {
        box.DropDownStyle = ComboBoxStyle.DropDownList; box.Dock = DockStyle.Top; box.FlatStyle = FlatStyle.Flat;
        box.BackColor = Color.FromArgb(31,43,59); box.ForeColor = Color.White;
        box.IntegralHeight = false; box.DropDownHeight = 160;
        box.DrawMode = DrawMode.OwnerDrawFixed;
        box.DrawItem += (_, e) => {
            if (e.Index < 0 || e.Index >= box.Items.Count || e.Graphics == null) return;
            using var background = new SolidBrush(box.BackColor);
            e.Graphics.FillRectangle(background,e.Bounds);
            TextRenderer.DrawText(e.Graphics,box.Items[e.Index]?.ToString() ?? "",box.Font,e.Bounds,box.ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
            e.DrawFocusRectangle();
        };
    }
    private static void Style(Button b,string text,Color color)
    {
        b.Text=text; b.BackColor=color; b.ForeColor=Color.White; b.Dock=DockStyle.Top;
        b.Height=44; b.Cursor=Cursors.Hand; b.AccessibleName=text;
    }
    private async Task RefreshStatus()
    {
        if (busy || refreshing || closing || selectingSource) return;
        refreshing = true;
        try {
            var inventory = await Task.Run(NetworkInventory.Read);
            // A user can commit a choice while adapter enumeration is in flight.
            if (busy || closing || selectingSource || IsDisposed)
                return;
            adapters = inventory;
            wifiAssociations.Clear();
            try {using var wifi=new WifiNative();foreach(var id in wifi.Interfaces())wifiAssociations[id]=wifi.CurrentAssociation(id);}catch(Exception e) when(e is Win32Exception or InvalidOperationException){ /* Friendly fallback labels; connection setup reports access errors. */ }
            if (state == "idle") {
                InternetSources.Refresh(source,InternetSources.Build(adapters,wifiAssociations,phoneSettings,retryWifi?.InterfaceId));
                RefreshDestinations();
                if (verifiedConnection is { } previous && previous.Identity != SourceIdentity)
                    verifiedConnection = null;
            }
            SampleTraffic();
            if (broker != null) {
                var reply=await broker.Send(new("status"));
                if (state != reply.State) state=reply.State;
                if (!reply.Ok) lastMessage=reply.Message;
                if (state=="idle" && sessionDestination != null) {
                    sessionDestination=null;
                    lastMessage="Sharing stopped after the connection changed; settings restored.";
                }
            }
            UpdateControls();
        } catch (Exception e) { lastMessage=Friendly(e); UpdateControls(); }
        finally { refreshing=false; if (!IsDisposed) UpdateControls(); }
    }
    private void UpdateControls()
    {
        bool radioPending=File.Exists(PhoneBackend.RadioJournal);
        bool phoneConnected=phoneSettings!=null&&wifiAssociations.GetValueOrDefault(phoneSettings.InterfaceId)?.Profile==phoneSettings.Profile;
        phoneAction.Text=phoneCancellation!=null ? "Cancel" : "Retry";
        phoneAction.AccessibleName=phoneAction.Text;
        phoneAction.Visible=phoneCancellation!=null || phoneRetry && !radioPending;
        phoneAction.Enabled=phoneCancellation!=null || (!busy && !refreshing && !selectingSource && !radioPending);
        useHotspot.Visible = !phoneConnected || source.SelectedItem is not InternetSource { IsPhone: true } || (phoneRetry && retrySourceKey == "iphone");
        useHotspot.Enabled = !busy && !selectingSource && !closing && !exitRequested && !radioPending;

        bool pending=File.Exists(RecoveryJournal.FilePath);
        bool ready=SelectedAdapter is Adapter { Connected:true, Gateway:true } a &&
                   cable.SelectedItem is Adapter { Connected:true } d && a.Id!=d.Id;
        source.Enabled=!busy && !selectingSource && (state is "idle" or "sharing") && (!pending || state=="sharing");
        cable.Enabled=!busy && state=="idle" && !pending;
        start.Text=pending && state is not "sharing" and not "existing" ? "Restore settings" : "Start sharing";
        start.Enabled=!busy && !refreshing && !selectingSource && (pending && state is not "sharing" and not "existing" || state=="idle" && ready);
        stop.Enabled=!busy && state is "sharing" or "existing" or "restore" or "conflict";
        string? verifiedMessage = verifiedConnection is { } verification && verification.Identity == SourceIdentity
            ? verification.Message : null;
        string sourceGuidance = source.SelectedItem switch
        {
            InternetSource { Adapter: { Connected: true, Gateway: true } } => "",
            InternetSource { Key: "wifi" } => "Select Wi-Fi to choose an available network.",
            InternetSource { IsPhone: false } => "Connect Ethernet to a network that provides internet.",
            _ => ""
        };
        status.Text = busy ? (phoneCancellation != null ? phoneProgress : "Working… keep the cable connected") :
            radioPending ? HotspotFeedback.BluetoothRestoreRequired :
            lastMessage.Length > 0 ? lastMessage :
            companionStartupError != null ? companionStartupError :
            state == "sharing" ? "Sharing enabled" :
            state == "existing" ? "Observing existing sharing" :
            pending ? "Previous session needs restoration" :
            verifiedMessage ?? sourceGuidance;
        status.Visible = status.Text.Length > 0;
        bool warning = !busy && (radioPending || state is "restore" or "conflict" ||
            lastMessage.Length > 0 && phoneRetry || lastMessage.Length == 0 && (companionStartupError != null || pending));
        bool success = !busy && !warning && lastMessage.Length == 0 &&
            (state == "sharing" || state == "idle" && verifiedMessage != null);
        status.ForeColor = warning ? Color.FromArgb(255,198,109) : success ? Color.FromArgb(103,220,170) : muted;
        companionStatus.Text = HotspotFeedback.CompanionStatus(DirectPhoneLink.IsSaved, phoneCancellation != null);
        companionStatus.Visible = companionStatus.Text.Length > 0 && companionStatus.Text != status.Text;
    }
    private async Task StartSharing()
    {
        if(busy) return;
        busy=true; lastMessage=""; UpdateControls();
        try {
            bool recovery=File.Exists(RecoveryJournal.FilePath);
            if(!recovery) {
                lastMessage="Verifying selected internet source…";
                await VerifySelectedSource(CancellationToken.None);
            }
            broker ??= await BrokerClient.ConnectAsync();
            var from=SelectedAdapter; var to=cable.SelectedItem as Adapter;
            var reply=await broker.Send(recovery ? new("recover") : new("start",from?.Id??Guid.Empty,to?.Id??Guid.Empty));
            state=reply.State; lastMessage=reply.Message;
            if(reply.Ok && state is "sharing" or "existing") {
                traffic=new(); sessionDestination=to!.Id; SampleTraffic();
                StartProbe();
            }
        } catch(Exception e) {
            lastMessage=Friendly(e);
            broker?.Dispose(); broker=null;
            state=File.Exists(RecoveryJournal.FilePath)?"restore":"idle";
        } finally { busy=false; UpdateControls(); }
    }
    private async Task<bool> StopSharing()
    {
        if(busy) return false;
        busy=true; UpdateControls(); SampleTraffic();
        try {
            broker ??= await BrokerClient.ConnectAsync();
            string prior=state;
            var reply=await broker.Send(new("stop"));
            state=reply.State; lastMessage=reply.Message;
            if(reply.Ok) {
                if(prior=="existing") lastMessage="Monitoring stopped. The pre-existing sharing connection was left running.";
                sessionDestination=null;
                broker.Dispose(); broker=null;
            }
            return reply.Ok;
        } catch(Exception e) { lastMessage=Friendly(e); return false; }
        finally { busy=false; UpdateControls(); }
    }
    private bool ConfigurePhone(IWin32Window owner, bool legacyBluetooth)
    {
        try
        {
            using var wifi = new WifiNative();
            using var setup = new PhoneSetupForm(wifi.Profiles(), phoneSettings, legacyBluetooth) { Icon = Icon };
            if (setup.ShowDialog(owner) != DialogResult.OK)
                return false;
            phoneSettings = setup.SelectedSettings;
            UpdateControls();
            return true;
        }
        catch (Exception e)
        {
            MessageBox.Show(owner, Friendly(e), "iPhone setup");
            return false;
        }
    }
     private void RefreshDestinations()
    {
        if(state!="idle") return;
        AdapterChoices.RefreshPicker(cable,InternetSources.Destinations(adapters,source.SelectedItem as InternetSource,phoneSettings));
        bool noDestination = cable.Items.Count == 0;
        destinationHint.Text = noDestination ? "No eligible Ethernet destination." : "";
        destinationHint.Visible = noDestination;
    }
    private void OpenWindowsWifi()
    {
        broker?.Dispose();
        broker = null;
        using var ownership = new Mutex(false, @"Global\TetherNest.Sharing.v1");
        bool held;
        try { held = ownership.WaitOne(0); }
        catch (AbandonedMutexException) { held = true; }
        if (!held)
            throw new InvalidOperationException("Another TetherNest operation is active.");
        try
        {
            WindowsWifiHandoff.Open(() => state == "idle" && !File.Exists(RecoveryJournal.FilePath) &&
                WindowsNetwork.Roles().Count == 0, info => System.Diagnostics.Process.Start(info));
            retryWifi = null;
            phoneRetry = false;
            lastMessage = "";
        }
        finally { ownership.ReleaseMutex(); }
    }
     private async Task VerifySelectedSource(CancellationToken token)
    {
        var selected=source.SelectedItem as InternetSource;
        var adapter=SelectedAdapter ?? throw new InvalidOperationException("Connect the selected Internet Source first.");
        string? before=null;
        if(adapter.Wifi) {
            using var wifi=new WifiNative();before=wifi.Current(adapter.Id);
            if(before==null || (selected!.IsPhone && (adapter.Id!=phoneSettings?.InterfaceId||before!=phoneSettings.Profile)) ||
                (selected!.Key=="wifi"&&adapter.Id==phoneSettings?.InterfaceId&&before==phoneSettings.Profile))
                throw new InvalidOperationException("The Wi-Fi connection changed. Select your Internet Source again.");
        }
        if(!NetworkInventory.Read().Any(a=>a.Id==adapter.Id&&a.Connected&&a.Gateway) || !await InternetProbe.Verify(adapter.Id,token))
            throw new InvalidOperationException("Internet could not be verified through the selected source. Check its connection or network sign-in page.");
        if(adapter.Wifi) {using var wifi=new WifiNative();if(wifi.Current(adapter.Id)!=before)throw new InvalidOperationException("Wi-Fi changed during verification. Select the source again.");}
    }
    private async Task SelectSource(bool retry=false)
    {
        if(busy || selectingSource || exitRequested) return;
        var choice = retry && retrySourceKey is { } key && !File.Exists(PhoneBackend.RadioJournal)
            ? source.Items.Cast<InternetSource>().FirstOrDefault(item => item.Key == key)
            : source.SelectedItem as InternetSource;
        if (choice == null)
        {
            if (retry)
            {
                lastMessage = "The previous Internet Source is unavailable. Choose a source to try again.";
                UpdateControls();
            }
            return;
        }
        selectingSource=true; verifiedConnection=null; UpdateControls();
        try {
            while(refreshing) await Task.Delay(25);
            if(exitRequested) return;
            retrySourceKey = choice.Key;
            if (retry)
                source.SelectedItem = choice;
            if (File.Exists(PhoneBackend.RadioJournal))
                throw new InvalidOperationException(HotspotFeedback.BluetoothRestoreRequired);
             if(choice.Key.StartsWith("ethernet") && choice.Adapter is not {Connected:true,Gateway:true})
                throw new InvalidOperationException("Connect the Ethernet adapter to a router or network that supplies internet, then retry.");
            if(state=="sharing" && !await StopSharing()) {phoneRetry=true; return;}
            if(state!="idle")throw new InvalidOperationException("Stop existing sharing before changing Internet Source.");
            if (choice.Key == "wifi")
                OpenWindowsWifi();
            else if (choice.IsPhone)
                await RunCompanionConnection(false, fromSource: true);
            else
                await VerifyEthernetSource();
        } catch(Exception e){lastMessage=Friendly(e);phoneRetry=true;}
        finally { selectingSource=false; await RefreshStatus(); UpdateControls(); }
    }
    private async Task VerifyEthernetSource()
    {
        broker?.Dispose();broker=null;
        using var ownership=new Mutex(false,@"Global\TetherNest.Sharing.v1");
        bool held;try{held=ownership.WaitOne(0);}catch(AbandonedMutexException){held=true;}
        if(!held)throw new InvalidOperationException("Another connection operation is active.");
        busy=true;phoneRetry=true;phoneCancellation=new();phoneProgress="Connecting selected source…";lastMessage="";UpdateControls();
        try {
            if(File.Exists(RecoveryJournal.FilePath)||WindowsNetwork.Roles().Count!=0)throw new InvalidOperationException("Restore or stop existing sharing before changing sources.");
            phoneProgress = "Checking internet through Ethernet…";
            UpdateControls();
            await VerifySelectedSource(phoneCancellation.Token);
            if (SourceIdentity is { } identity)
                verifiedConnection = (identity, "Ethernet internet verified. Windows may still route other traffic through Wi-Fi or a VPN.");
             phoneRetry=false;
        }catch(OperationCanceledException){lastMessage="Connection cancelled; previous Wi-Fi restoration attempted.";}
        catch(Exception e){lastMessage=Friendly(e);}
        finally {phoneCancellation.Dispose();phoneCancellation=null;busy=false;ownership.ReleaseMutex();}
    }
    private async Task ConnectLegacyPhone()
    {
        if(phoneCancellation!=null){phoneCancellation.Cancel();return;}
        if (busy || selectingSource || closing || exitRequested || connectionCoordinator.IsRunning)
            return;
        selectingSource = true;
        try { await ConnectLegacyPhoneCore(); }
        finally { selectingSource = false; await RefreshStatus(); UpdateControls(); }
    }

    private async Task ConnectLegacyPhoneCore()
    {
        while (refreshing)
            await Task.Delay(25);
        if (exitRequested)
            return;
        if (state == "sharing" && !await StopSharing())
            return;
        if (state != "idle" || File.Exists(RecoveryJournal.FilePath))
        {
            lastMessage = "Restore or stop sharing before connecting.";
            return;
        }
        phoneRetry=true;
        if (!File.Exists(PhoneBackend.RadioJournal) && phoneSettings == null && !ConfigurePhone(this, legacyBluetooth: true))
        {
            lastMessage = "Legacy iPhone setup was not completed.";
            return;
        }
        // An idle helper can own the global mutex; release it before connecting.
        broker?.Dispose();broker=null;
        using var ownership=new Mutex(false,@"Global\TetherNest.Sharing.v1");
        bool held;try{held=ownership.WaitOne(0);}catch(AbandonedMutexException){held=true;}
        if(!held){lastMessage="Another TetherNest operation is active. Finish it before connecting.";UpdateControls();return;}
        busy=true;phoneCancellation=new();phoneProgress="Connecting to iPhone…";lastMessage="";UpdateControls();
        try {
            if(File.Exists(RecoveryJournal.FilePath)||WindowsNetwork.Roles().Count!=0)
                throw new InvalidOperationException("Stop sharing before changing your internet connection.");
            if(File.Exists(PhoneBackend.RadioJournal)){await PhoneBackend.RecoverBluetooth();lastMessage="Bluetooth restored. Connect to iPhone when ready.";return;}
            using(var wifi=new WifiNative())if(!wifi.Profiles().Any(p=>p.InterfaceId==phoneSettings!.InterfaceId&&p.Name==phoneSettings.Profile))
                throw new InvalidOperationException("Saved hotspot not found. Select Settings → Link your iPhone.");
            await PhoneConnection.Connect(new PhoneBackend(phoneSettings!),phoneSettings!.Profile,message=>{
                phoneProgress=message;UpdateControls();},phoneCancellation.Token);
            phoneRetry = false;
            verifiedConnection = (ConnectionIdentity(phoneSettings.InterfaceId, phoneSettings.Profile), "iPhone hotspot connected · internet verified");
            StartProbe();
        }catch(OperationCanceledException){lastMessage="Connection cancelled. Bluetooth restored.";}
        catch(Exception e){lastMessage=Friendly(e);}
        finally{phoneCancellation.Dispose();phoneCancellation=null;busy=false;ownership.ReleaseMutex();}
    }
    private void SampleTraffic()
    {
        if(sessionDestination is not Guid id) return;
        try {
            var sample=NetworkInventory.Find(id).GetIPStatistics();
            traffic.Update(id,sample.BytesReceived,sample.BytesSent);
            trafficLabel.Text=$"Shared Internet traffic: {Bytes(traffic.Received+traffic.Sent)}";
        } catch { traffic.Gap(); trafficLabel.Text="Shared Internet traffic: adapter unavailable"; }
    }
    private static string Bytes(long n) => n>=1048576 ? $"{n/1048576d:0.0} MB" : $"{n/1024d:0.0} KB";
    private void StartProbe()
    {
        if(probe!=null) return;
        probe=new(); _=ProbeLoop(probe);
    }
    private async Task ProbeLoop(CancellationTokenSource owner)
    {
        try {
            while(!owner.IsCancellationRequested) {
                using var ping=new Ping();
                try {
                    var reply=await ping.SendPingAsync(System.Net.IPAddress.Parse("1.1.1.1"),TimeSpan.FromSeconds(2),new byte[32],null,owner.Token);
                    if(probe!=owner || IsDisposed) break;
                    latency.Text=reply.Status==IPStatus.Success?$"{reply.RoundtripTime} ms":"No reply";
                } catch(PingException) { if(probe==owner) latency.Text="Unavailable"; }
                await Task.Delay(3000,owner.Token);
            }
        } catch(OperationCanceledException) { }
        finally { owner.Dispose(); }
    }
    private void StopProbe() { var old=probe; probe=null; old?.Cancel(); latency.Text="—"; }
    private void ShowDetails(IWin32Window? owner = null)
    {
        string inventory=string.Join("\n\n",adapters.Where(a=>a.Physical).Select(a=>$"{a.Name}\n{a.Description}\n{(a.Connected?"Link up":"Link down")} · {a.Speed/1000000} Mbps\nIPv4: {a.Addresses}"));
        string sources=string.Join("\n",AdapterChoices.Sources(adapters).Select(a=>$"{a}: {a.Name} ({a.Description})"));
        string resume = lastResumeReceived is { } time ? time.ToString("G") : "None since launch";
        string transport = DirectPhoneLink.IsSaved ? "Saved PC-initiated link" :
            bleHost != null ? "Older Windows GATT listener" : "No direct iPhone link saved";
        string text = $"Power notifications: {powerNotificationStatus}\n" +
            $"Last Windows resume received: {resume}\nWake recovery: {wakeRecoveryOutcome}\n\n" +
            $"iPhone Bluetooth transport: {transport}\n" +
            $"Bluetooth listener: {bleHost?.AdvertisementDiagnostic ?? "No provider currently available."}\n\n" +
            "BLE connection timings (receipt means notification scheduled):\n"+connectionTiming+"\n\n"+"Eligible internet sources:\n"+sources+"\n\nWindows adapter details (may include inactive entries):\n"+inventory+"\n\nSession cable traffic includes local traffic, not just internet usage.\n"+
            $"Received: {Bytes(traffic.Received)} · Sent: {Bytes(traffic.Sent)}\n"+
            "Laptop ping may follow a VPN or another route; no reply may mean ICMP is blocked.\n\n"+
            "Recovery record: "+RecoveryJournal.FilePath+"\n"+
            "If recovery is blocked by changed settings, leave those settings intact and inspect this record before manual repair. Reconnect the same adapter before retrying.\n\n"+
            "Tray Connect and a BLE-configured iPhone source ask the Companion to start Personal Hotspot over Bluetooth LE, then join the saved hotspot. " +
            "Older Bluetooth connection options are available in Settings → Advanced → Bluetooth troubleshooting. " +
            "When wake recovery is enabled, TetherNest checks preferred Wi-Fi before trying the iPhone. Start sharing separately to share over Ethernet.";
        using var settings = new Form { Text = "TetherNest · Connection diagnostics", ClientSize = new Size(540,480),
            StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false };
        var tabs = new TabControl { Dock = DockStyle.Fill };
        var page = new TabPage("Connection diagnostics");
        page.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Vertical, Text = text.Replace("\n", Environment.NewLine),
            BackColor = BackColor, ForeColor = ForeColor, Font = Font, BorderStyle = BorderStyle.None });
        tabs.TabPages.Add(page); settings.Controls.Add(tabs); settings.ShowDialog(owner ?? this);
    }
    private static string Friendly(Exception e) => e is Win32Exception { NativeErrorCode:1223 } ?
        "Administrator approval was cancelled. Sharing was not started." : e.Message;
    private void ShowFromTray()
    {
        Show(); WindowState = FormWindowState.Normal; Activate();
    }
    private async void RequestExit()
    {
        if(exitRequested || !LeaveSettings(exiting: true)) return;
        exitRequested = true;
        wakeWaiting?.Cancel();
        phoneCancellation?.Cancel();
        while(busy && !IsDisposed) await Task.Delay(100);
        if(!IsDisposed) Close();
    }
    private async void OnClosing(object? sender,FormClosingEventArgs e)
    {
        if(closing) return;
        if(e.CloseReason == CloseReason.UserClosing && !exitRequested) {
            e.Cancel=true; Hide(); return;
        }
        if(busy) { phoneCancellation?.Cancel(); e.Cancel=true; return; }
        if(broker!=null) {
            e.Cancel=true;
            if(!await StopSharing()) { exitRequested=false; ShowFromTray(); return; }
            closing=true; Close();
        }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopPowerNotifications();
            companionLifetime.Cancel();
            wakeWaiting?.Cancel();
            bleHost?.Dispose();
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
            Icon?.Dispose();
            timer.Dispose();
            StopProbe();
            broker?.Dispose();
        }
        base.Dispose(disposing);
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e); int dark=1,rounded=2;
        _=DwmSetWindowAttribute(Handle,20,ref dark,4); _=DwmSetWindowAttribute(Handle,33,ref rounded,4);
    }
}
