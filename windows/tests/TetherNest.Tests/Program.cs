using TetherNest;
using TetherNest.Core;
using System.Runtime.InteropServices;
using Windows.Devices.Bluetooth;
using AdvertisementStatus = Windows.Devices.Bluetooth.GenericAttributeProfile.GattServiceProviderAdvertisementStatus;

internal static class Program
{
    static readonly Guid Source=Guid.Parse("11111111-1111-1111-1111-111111111111");
    static readonly Guid Dest=Guid.Parse("22222222-2222-2222-2222-222222222222");
    static int count;
    static void Check(bool good,string name) { if(!good) throw new Exception("FAIL: "+name); Console.WriteLine("PASS: "+name); count++; }
    static void Throws(Action action,string name) { try { action(); } catch(InvalidOperationException) { Check(true,name);return; } throw new Exception("Expected rejection: "+name); }
    [STAThread]
    static int Main(string[] args)
    {
        try {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Console.WriteLine("Architecture: "+RuntimeInformation.ProcessArchitecture);
            if(args.Contains("--phone-inspect")) {
                using var wifi=new WifiNative();var profiles=wifi.Profiles();
                Check(profiles.Length>0,"native WLAN enumerates saved profiles without passwords");
                foreach(var id in wifi.Interfaces()){
                    var current=wifi.Current(id);Console.WriteLine("Wi-Fi connected profile: "+current);
                    if(current!=null)Check(new PhoneBackend(new(id,current)).VerifyInternet(CancellationToken.None).GetAwaiter().GetResult(),"bound HTTPS internet verification works on current Wi-Fi");
                }
                var radios=Windows.Devices.Radios.Radio.GetRadiosAsync().AsTask().GetAwaiter().GetResult();
                Console.WriteLine("Bluetooth radios: "+radios.Count(r=>r.Kind==Windows.Devices.Radios.RadioKind.Bluetooth));
                Check(radios.Any(r=>r.Kind==Windows.Devices.Radios.RadioKind.Bluetooth),"WinRT can inspect real Bluetooth radio without toggling it");
            }
            if(args.Contains("--wifi-scan")) {
                using var wifi=new WifiNative();wifi.RequestScan();PumpFor(4200);var visible=wifi.Available();
                Console.WriteLine($"Native nearby networks: {visible.Length}; without saved profile: {visible.Count(n=>n.Profile==null)}");
                Check(visible.All(n=>n.Signal>=0&&n.Signal<=100),"native available-network signal fields parse correctly");
            }
            TestPowerSequence();
            if (args.Contains("--power-registration"))
                TestPowerRegistration();
            TestAccessoryAdvertisement();
            TestBleAdvertisementStartup().GetAwaiter().GetResult();
            TestBleProviderAvailability().GetAwaiter().GetResult();
            TestIntegratedHotspot().GetAwaiter().GetResult();
            TestDirectBleExchange().GetAwaiter().GetResult();
            TestDirectGattDiscoveryRetry().GetAwaiter().GetResult();
            TestCompanionStatus();
            TestSettingsNavigation();
            TestPhoneSetupTransaction().GetAwaiter().GetResult();
            TestWindowsWifiHandoff();
            TestDirectSetupDiscoveryFallback().GetAwaiter().GetResult();
            TestSession();
            TestAutomaticRestoration();
            TestPhoneConnection().GetAwaiter().GetResult();
            TestSourceChoices();
            TestWifiAssociation();
            TestInternetSources();
            TestVisibleWifi();
            TestWifiConnection().GetAwaiter().GetResult();
            if(args.Contains("--inspect")) {
                string journalDir=Path.Combine(Environment.CurrentDirectory,"windows",".build","journal-check-"+Guid.NewGuid().ToString("N"));
                RecoveryJournal.Prepare(journalDir);
                var diskJournal=new RecoveryJournal(journalDir);
                var baseline=new Snapshot(new(),new(true,true,"DHCP",false));
                var record=new JournalRecord(1,Guid.NewGuid(),Source,Dest,baseline,baseline,false,"prepared");
                diskJournal.Save(record);
                Check(diskJournal.Load().Before.SameAs(baseline),"protected journal round-trips durable state");
                diskJournal.Save(record with {Version=999});
                Throws(()=>diskJournal.Load(),"unknown journal version is rejected");
                diskJournal.Clear();Directory.Delete(journalDir);
                Check(!diskJournal.Exists,"verified journal can be cleared");
                var actual=NetworkInventory.Read();
                Console.WriteLine("Physical Wi-Fi: "+actual.Count(a=>a.Physical&&a.Wifi&&a.Connected));
                Console.WriteLine("Physical Ethernet link up: "+actual.Count(a=>a.Physical&&a.Ethernet&&a.Connected));
                Console.WriteLine("Existing shared adapters: "+WindowsNetwork.Roles().Count);
                string executable=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"TetherNest.exe"));
                using var helper=BrokerClient.ConnectAsync(false,executable).GetAwaiter().GetResult();
                var inspected=helper.Send(new("inspect")).GetAwaiter().GetResult();
                Check(inspected.Ok,"real broker handshake and read-only ICS inspection");
                var refused=helper.Send(new("not-a-command")).GetAwaiter().GetResult();
                Check(!refused.Ok,"broker rejects unsupported/untrusted commands");
            }
            if(args.Length>0 && args[0].EndsWith(".png",StringComparison.OrdinalIgnoreCase)) {



                var samples=new[]{new VisibleWifi(Source,"01","Office Wi-Fi","Office",82,true,true,true),
                    new VisibleWifi(Source,"02","New nearby network",null,65,true,false,true),
                    new VisibleWifi(Source,"03","Guest Wi-Fi",null,45,false,false,true)};
                using(var picker=new WifiPickerForm(()=>Task.FromResult(false),_=>Task.FromResult(samples))) {
                    picker.Show();PumpFor(200);
                    var buttons=picker.Controls.Cast<Control>().SelectMany(Descendants).OfType<Button>().ToArray();
                    Check(buttons.All(b=>b.ClientSize.Height>=TextRenderer.MeasureText(b.Text,b.Font).Height+8&&b.ClientSize.Width>=TextRenderer.MeasureText(b.Text,b.Font).Width),"Wi-Fi dialog buttons fit full text at current display scaling");
                    var list=picker.Controls.Cast<Control>().SelectMany(Descendants).OfType<ListBox>().Single();list.SelectedIndex=1;
                    Check(buttons.Any(b=>b.Text=="Open in Windows"),"new nearby network exposes Windows setup instead of pretending it has credentials");
                    using var shot=new Bitmap(picker.Width,picker.Height);picker.DrawToBitmap(shot,new Rectangle(0,0,picker.Width,picker.Height));
                    shot.Save(Path.Combine(Path.GetDirectoryName(args[0])!,"wifi-dialog-preview.png"));
                    buttons.Single(b=>b.Text=="Refresh").PerformClick();PumpFor(100);
                    Check(list.SelectedItem is VisibleWifi {SsidKey:"02"},"scan refresh preserves selected network");
                    list.SelectedIndex=0;buttons.Single(b=>b.Text=="Connect").PerformClick();PumpFor(100);
                    Check(picker.SelectedProfile==new WifiProfile(Source,"Office"),"saved visible network returns its actual Windows profile");
                }
                using var form=new MainForm(false);
                form.Show();
                PumpFor(1800);
                Check(form.IsIdle,"real UI opens without connection management or sharing");
                                bool link=NetworkInventory.Read().Any(a=>a.Physical&&a.Ethernet&&a.Connected);
                Check(form.SharingReady==link,link?"detected Wi-Fi and cable enable Start sharing":"disconnected cable correctly prevents sharing without blocking phone setup");
                var sourceField=typeof(MainForm).GetField("source",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                var sourcePicker=(ComboBox)sourceField.GetValue(form)!;
                Check(sourcePicker.Items.Cast<InternetSource>().Count(x=>x.IsPhone)==1,"dropdown keeps one persistent iPhone choice");
                var actionField=typeof(MainForm).GetField("phoneAction",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                var phoneAction=(Button)actionField.GetValue(form)!;
                Check(!phoneAction.Visible,"Cancel and Retry are absent on idle startup");
                sourcePicker.SelectedIndex=sourcePicker.Items.Cast<InternetSource>().ToList().FindIndex(x=>x.IsPhone);
                PumpFor(100);
                Check(form.IsIdle && !phoneAction.Visible,"programmatic iPhone selection never starts Bluetooth or shows Cancel");
                var retryField=typeof(MainForm).GetField("phoneRetry",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                var update=typeof(MainForm).GetMethod("UpdateControls",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                retryField.SetValue(form,true);update.Invoke(form,null);
                Check(phoneAction.Visible&&phoneAction.Text=="Retry","failed or cancelled iPhone intent exposes Retry");
                var cancelField=typeof(MainForm).GetField("phoneCancellation",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                using(var cancellation=new CancellationTokenSource()) {
                    cancelField.SetValue(form,cancellation);update.Invoke(form,null);phoneAction.PerformClick();
                    Check(cancellation.IsCancellationRequested&&phoneAction.Text=="Cancel","Cancel action cancels the in-flight connection");
                    cancelField.SetValue(form,null);
                }
                retryField.SetValue(form,false);update.Invoke(form,null);
                Console.WriteLine("Live source choices: "+form.SourceChoiceCount);
                using var bitmap=new Bitmap(form.Width,form.Height);
                form.DrawToBitmap(bitmap,new Rectangle(0,0,form.Width,form.Height));
                bitmap.Save(args[0]);
                form.Close(); PumpFor(100);
                Check(!form.IsDisposed && !form.Visible,"window close hides to tray without exiting");
                var probeField=typeof(MainForm).GetField("probe",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                Check(probeField.GetValue(form) is CancellationTokenSource {IsCancellationRequested:false},"ping remains active while hidden in tray");
                var trayField=typeof(MainForm).GetField("tray",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
                var tray=(NotifyIcon)trayField.GetValue(form)!;
                Check(tray.Visible,"notification icon remains available after window close");
                tray.ContextMenuStrip!.Items.Cast<ToolStripItem>().Single(i=>i.Text=="Open TetherNest").PerformClick(); PumpFor(100);
                Check(form.Visible,"tray Open restores the window");
                tray.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(i=>i.Text=="Exit").PerformClick(); PumpFor(100);
                Check(form.IsDisposed,"tray Exit closes the idle app and disposes monitoring");
            }
            Console.WriteLine(count+" checks passed.");
            return 0;
        } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
    }
    static void PumpFor(int ms) { var until=DateTime.UtcNow.AddMilliseconds(ms); while(DateTime.UtcNow<until) {Application.DoEvents();Thread.Sleep(10);} }
    static IEnumerable<Control> Descendants(Control parent) {yield return parent;foreach(Control child in parent.Controls)foreach(var descendant in Descendants(child))yield return descendant;}
    static void TestPowerSequence()
    {
        var cycle = new SuspendResumeCycle();
        Check(cycle.Accept(WindowsPowerEvent.Suspend) && !cycle.Accept(WindowsPowerEvent.Suspend),
            "duplicate suspend runs suspend handling once");
        Check(cycle.Accept(WindowsPowerEvent.ResumeAutomatic) && !cycle.Accept(WindowsPowerEvent.ResumeFromUser) &&
            !cycle.Accept(WindowsPowerEvent.ResumeAutomatic),
            "automatic resume and user resume schedule one recovery for the cycle");
        Check(cycle.Accept(WindowsPowerEvent.Suspend) && cycle.Accept(WindowsPowerEvent.ResumeFromUser) &&
            !cycle.Accept(WindowsPowerEvent.ResumeAutomatic),
            "a second sleep rearms recovery and also coalesces the opposite resume order");

        var earlyResume = new SuspendResumeCycle();
        Check(!earlyResume.Accept((WindowsPowerEvent)0) &&
            earlyResume.Accept(WindowsPowerEvent.ResumeAutomatic) &&
            !earlyResume.Accept(WindowsPowerEvent.ResumeFromUser),
            "the first resume is handled if registration missed suspend, and unknown events are ignored");
    }

    static void TestPowerRegistration()
    {
        using var notifications = new WindowsPowerNotifications((_, _) => { });
        Check(notifications.IsRegistered, "native Windows power callback registration succeeds on this host");
        Check(notifications.Unregister() == 0 && !notifications.IsRegistered,
            "native Windows power callback unregisters successfully");
    }

    static void TestAccessoryAdvertisement()
    {
        var parameters = BleHost.CreateAdvertisingParameters();
        using var reader = Windows.Storage.Streams.DataReader.FromBuffer(parameters.ServiceData);
        var marker = new byte[reader.UnconsumedBufferLength];
        reader.ReadBytes(marker);
        Check(parameters.IsConnectable && parameters.IsDiscoverable &&
            marker.SequenceEqual(new byte[] { 0x54, 0x4E, 0x30, 0x31 }),
            "the connectable and discoverable GATT advertisement requests exactly the four TN01 bytes");
    }

    static async Task TestBleAdvertisementStartup()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var startup = new BleAdvertisementStartup();
        var waiting = startup.WaitAsync(deadline.Token);
        startup.Observe(AdvertisementStatus.Aborted, BluetoothError.Success);
        Check(!waiting.IsCompleted && !startup.IsAdvertising, "BLE waits through Aborted/Success");
        startup.Observe(AdvertisementStatus.Started, BluetoothError.Success);
        await waiting;
        Check(startup.IsAdvertising, "BLE startup completes when Started follows transient Aborted");

        // Windows can resume advertising on the same service after a status change.
        startup.Observe(AdvertisementStatus.Aborted, BluetoothError.Success);
        Check(!startup.IsAdvertising, "BLE status reflects advertising interruption after startup");
        startup.Observe(AdvertisementStatus.StartedWithoutAllAdvertisementData, BluetoothError.Success);
        Check(startup.IsAdvertising, "BLE status recovers when the same provider resumes advertising");

        var partial = new BleAdvertisementStartup();
        partial.Observe(AdvertisementStatus.StartedWithoutAllAdvertisementData, BluetoothError.Success);
        await partial.WaitAsync(deadline.Token);
        Check(partial.IsAdvertising, "BLE accepts StartedWithoutAllAdvertisementData at startup");

        var failed = new BleAdvertisementStartup();
        var failure = failed.WaitAsync(deadline.Token);
        failed.Observe(AdvertisementStatus.Aborted, BluetoothError.RadioNotAvailable);
        try
        {
            await failure;
            throw new Exception("Expected nonzero Bluetooth error to stop startup");
        }
        catch (InvalidOperationException e)
        {
            Check(e.Message.Contains("Aborted") && e.Message.Contains("RadioNotAvailable"),
                "BLE fails on a real error and reports the paired status and Bluetooth error");
        }

        var timedOut = new BleAdvertisementStartup();
        using var cancellation = new CancellationTokenSource();
        var timeout = timedOut.WaitAsync(cancellation.Token);
        timedOut.Observe(AdvertisementStatus.Aborted, BluetoothError.Success);
        cancellation.Cancel();
        try
        {
            await timeout;
            throw new Exception("Expected the BLE startup wait to respect its deadline");
        }
        catch (TimeoutException e)
        {
            Check(e.Message.Contains("Aborted") && e.Message.Contains("Success (0)"),
                "BLE timeout reports the last transient status and Bluetooth error");
        }
    }
    static async Task TestBleProviderAvailability()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var advertising = new BleAdvertisementStartup();
        advertising.Observe(AdvertisementStatus.Started, BluetoothError.Success);
        await advertising.WaitAsync(deadline.Token);

        int restarts = 0;
        var current = AdvertisementStatus.Stopped;
        await advertising.WaitForAvailabilityAsync(() => current, () => false, () =>
        {
            restarts++;
            current = AdvertisementStatus.Started;
        }, deadline.Token);
        Check(restarts == 1, "an already-started provider that later stopped re-advertises once before waiting for a phone");

        await advertising.WaitForAvailabilityAsync(() => AdvertisementStatus.Started, () => false,
            () => restarts++, deadline.Token);
        await advertising.WaitForAvailabilityAsync(() => AdvertisementStatus.StartedWithoutAllAdvertisementData, () => false,
            () => restarts++, deadline.Token);
        await advertising.WaitForAvailabilityAsync(() => AdvertisementStatus.Stopped, () => true,
            () => restarts++, deadline.Token);
        Check(restarts == 1, "a started advertisement or an active subscription is left alone");

        advertising.Observe(AdvertisementStatus.Aborted, BluetoothError.Success);
        int reads = 0;
        await advertising.WaitForAvailabilityAsync(
            () => ++reads == 1 ? AdvertisementStatus.Aborted : AdvertisementStatus.Started,
            () => false, () => restarts++, deadline.Token);
        Check(restarts == 1 && reads == 2, "transient Aborted/Success is allowed to recover without restarting advertising");

        advertising.Observe(AdvertisementStatus.Aborted, BluetoothError.RadioNotAvailable);
        current = AdvertisementStatus.Aborted;
        await advertising.WaitForAvailabilityAsync(() => current, () => false, () =>
        {
            restarts++;
            current = AdvertisementStatus.Started;
        }, deadline.Token);
        Check(restarts == 2, "a reported nonzero abort can re-advertise on the same provider");

        using var failed = new CancellationTokenSource();
        int retryCount = 0;
        var retry = advertising.WaitForAvailabilityAsync(() => AdvertisementStatus.Stopped, () => false,
            () => retryCount++, failed.Token);
        failed.CancelAfter(400);
        try
        {
            await retry;
            throw new Exception("Expected the stopped provider wait to be cancelled");
        }
        catch (OperationCanceledException)
        {
            Check(retryCount == 1, "a provider that stays stopped does not loop re-advertising");
        }
    }

    static async Task TestIntegratedHotspot()
    {
        var stages = new List<HotspotStage>();
        var events = new List<string>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new FakeHotspot { Prepare = _ => ready.Task };
        var connection = BleHotspotConnection.Connect(backend, "Phone", stages.Add, events.Add, CancellationToken.None);
        Check(stages.SequenceEqual([HotspotStage.CheckingWifi, HotspotStage.StartingBluetooth]) &&
            backend.Calls.SequenceEqual(["current", "prepare"]),
            "an early click waits for the provider before starting the subscription phase");
        ready.SetResult();
        await connection;
        Check(stages.SequenceEqual([HotspotStage.CheckingWifi, HotspotStage.StartingBluetooth,
            HotspotStage.WaitingForCompanion, HotspotStage.SendingRequest, HotspotStage.JoiningHotspot,
            HotspotStage.VerifyingInternet]) &&
            backend.Calls.Count(call => call == "send") == 1 && events.Contains("Internet verified (HTTPS 204)"),
            "one indication leads to Wi-Fi and HTTPS verification without requiring a scheduling receipt");

        stages.Clear();
        backend = new FakeHotspot { Subscribe = _ => Task.FromCanceled(new CancellationToken(true)) };
        try
        {
            await BleHotspotConnection.Connect(backend, "Phone", stages.Add, events.Add, CancellationToken.None);
            throw new Exception("Expected a subscription timeout");
        }
        catch (OperationCanceledException)
        {
            Check(stages.Last() == HotspotStage.WaitingForCompanion &&
                !backend.Calls.Contains("send") && !backend.Calls.Contains("join Phone"),
                "subscription timeout sends no reset and keeps the current Wi-Fi");
        }

        stages.Clear();
        backend = new FakeHotspot { Send = _ => Task.FromException(new InvalidOperationException("GATT unreachable")) };
        try
        {
            await BleHotspotConnection.Connect(backend, "Phone", stages.Add, events.Add, CancellationToken.None);
            throw new Exception("Expected a failed indication");
        }
        catch (InvalidOperationException e) when (e.Message == "GATT unreachable")
        {
            Check(stages.Last() == HotspotStage.SendingRequest && backend.Calls.Count(call => call == "send") == 1 &&
                !backend.Calls.Contains("join Phone"),
                "undelivered indication stops in the send phase without resending or changing Wi-Fi");
        }

        stages.Clear();
        backend = new FakeHotspot { CheckInternet = _ => Task.FromCanceled<bool>(new CancellationToken(true)) };
        try
        {
            await BleHotspotConnection.Connect(backend, "Phone", stages.Add, events.Add, CancellationToken.None);
            throw new Exception("Expected an internet verification timeout");
        }
        catch (OperationCanceledException)
        {
            Check(stages.Last() == HotspotStage.VerifyingInternet &&
                backend.Calls.Contains("join Phone") && backend.Calls.Contains("join Office") &&
                backend.Profile == "Office",
                "internet timeout after association restores the previous Wi-Fi and retains the failed stage");
        }

        backend = new FakeHotspot { Profile = "Phone" };
        await BleHotspotConnection.Connect(backend, "Phone", stages.Add, events.Add, CancellationToken.None);
        Check(backend.Calls.SequenceEqual(["current", "verify"]),
            "an already-working hotspot is verified without waiting for Bluetooth or sending a reset");

        var coordinator = new ConnectionCoordinator();
        bool triedPhone = false;
        await coordinator.Run(true, _ => Task.FromResult(true), _ =>
        {
            triedPhone = true;
            return Task.CompletedTask;
        }, CancellationToken.None);
        Check(!triedPhone, "working preferred Wi-Fi on wake skips the entire Bluetooth flow");

        string waiting = HotspotFeedback.Failure(HotspotStage.WaitingForCompanion, false, "", true);
        string sending = HotspotFeedback.Failure(HotspotStage.SendingRequest, false, "GATT unavailable", false);
        string delivered = HotspotFeedback.Failure(HotspotStage.JoiningHotspot, true, "", true);
        string unconfirmed = HotspotFeedback.Failure(HotspotStage.JoiningHotspot, false, "", true);
        string offline = HotspotFeedback.Failure(HotspotStage.VerifyingInternet, true, "", true);
        const string unreachable = "Couldn’t reach your iPhone. Make sure it’s nearby and Bluetooth is on.";
        Check(waiting == unreachable && sending == unreachable,
            "unreachable iPhone errors use only nearby and Bluetooth guidance");
        Check(HotspotFeedback.Progress(HotspotStage.WaitingForCompanion) == "Trying to reach your iPhone…" &&
            unconfirmed.EndsWith("Select Use iPhone hotspot to try again.", StringComparison.Ordinal),
            "waiting and an unconfirmed hotspot join give no phone-side instructions");
        Check(delivered.Contains("iPhone responded") && delivered.Contains("could not join") &&
            !unconfirmed.Contains("iPhone responded"),
            "association failure only claims an iPhone response when the receipt was confirmed");
        Check(offline.Contains("Windows joined") && offline.Contains("cellular data"),
            "internet failure after joining gives different guidance from association failure");
    }

    static async Task TestDirectGattDiscoveryRetry()
    {
        var stages = new List<HotspotStage>();
        var diagnostics = new List<string>();
        const string unreachable = "iPhone service lookup: Unreachable. Matching services: 0.";
        int attempts = 0;
        int holds = 0;
        var recovered = new FakeHotspot
        {
            Subscribe = token => DirectGattSession.DiscoverWithRetryAsync(_ =>
            {
                attempts++;
                return holds == 1 ? Task.CompletedTask : Task.FromException(new DirectGattUnavailableException(unreachable));
            }, diagnostics.Add, token, _ =>
            {
                holds++;
                return Task.CompletedTask;
            })
        };
        await BleHotspotConnection.Connect(recovered, "Phone", stages.Add, _ => { }, CancellationToken.None);
        Check(attempts == 2 && holds == 1 && recovered.Calls.Count(call => call == "send") == 1 &&
            diagnostics.Count == 1 && diagnostics[0].Contains(unreachable, StringComparison.Ordinal),
            "direct GATT holds the session after Unreachable, then discovers and resets once");

        attempts = 0;
        holds = 0;
        stages.Clear();
        var expired = new FakeHotspot
        {
            CompanionWaitSeconds = 1,
            Subscribe = token => DirectGattSession.DiscoverWithRetryAsync(_ =>
            {
                attempts++;
                return Task.FromException(new DirectGattUnavailableException(unreachable));
            }, _ => { }, token, ct =>
            {
                holds++;
                return Task.Delay(Timeout.InfiniteTimeSpan, ct);
            })
        };
        try
        {
            await BleHotspotConnection.Connect(expired, "Phone", stages.Add, _ => { }, CancellationToken.None);
            throw new Exception("Expected the direct GATT stage deadline");
        }
        catch (OperationCanceledException)
        {
            Check(attempts == 1 && holds == 1 && stages.Last() == HotspotStage.WaitingForCompanion &&
                !expired.Calls.Contains("send") && !expired.Calls.Contains("join Phone"),
                "direct GATT deadline stops session recovery with zero writes");
        }

        attempts = 0;
        holds = 0;
        diagnostics.Clear();
        var denied = new FakeHotspot
        {
            Subscribe = token => DirectGattSession.DiscoverWithRetryAsync(_ =>
            {
                attempts++;
                return Task.FromException(new InvalidOperationException("iPhone service lookup: AccessDenied."));
            }, diagnostics.Add, token, _ =>
            {
                holds++;
                return Task.CompletedTask;
            })
        };
        try
        {
            await BleHotspotConnection.Connect(denied, "Phone", _ => { }, _ => { }, CancellationToken.None);
            throw new Exception("Expected direct GATT access denial");
        }
        catch (InvalidOperationException e) when (e.Message.Contains("AccessDenied", StringComparison.Ordinal))
        {
            Check(attempts == 1 && holds == 0 && diagnostics.Count == 0 && !denied.Calls.Contains("send"),
                "direct GATT keeps access errors distinct and stops before writing");
        }
    }

    static async Task TestDirectSetupDiscoveryFallback()
    {
        var attempts = new List<string?>();
        var messages = new List<string>();
        string identity = await DirectPhoneLink.VerifyWithDiscoveryFallbackAsync("stale-test-identity", (candidate, _) =>
        {
            attempts.Add(candidate);
            return candidate != null
                ? Task.FromException<string>(new DirectGattUnavailableException("iPhone service lookup: Unreachable. Matching services: 0."))
                : Task.FromResult("authenticated-scan-identity");
        }, messages.Add, CancellationToken.None);
        Check(attempts.SequenceEqual(["stale-test-identity", null]) &&
            identity == "authenticated-scan-identity" &&
            messages.Contains("Looking for your iPhone…"),
            "an unreachable migration identity falls back to scanning and returns the authenticated scan identity");

        attempts.Clear();
        identity = await DirectPhoneLink.VerifyWithDiscoveryFallbackAsync("saved-identity", (candidate, _) =>
        {
            attempts.Add(candidate);
            return Task.FromResult("authenticated-saved-identity");
        }, _ => { }, CancellationToken.None);
        Check(attempts.SequenceEqual(["saved-identity"]) && identity == "authenticated-saved-identity",
            "a working saved iPhone identity is verified without a scan");

        attempts.Clear();
        try
        {
            await DirectPhoneLink.VerifyWithDiscoveryFallbackAsync("reachable-identity", (candidate, _) =>
            {
                attempts.Add(candidate);
                return Task.FromException<string>(new InvalidOperationException("The receipt did not authenticate."));
            }, _ => { }, CancellationToken.None);
            throw new Exception("Expected the verification authentication failure to propagate");
        }
        catch (InvalidOperationException e) when (e.Message == "The receipt did not authenticate.")
        {
            Check(attempts.SequenceEqual(["reachable-identity"]),
                "a reachable candidate with failed authentication does not produce an identity to save");
        }

        attempts.Clear();
        identity = await DirectPhoneLink.VerifyWithDiscoveryFallbackAsync(null, (candidate, _) =>
        {
            attempts.Add(candidate);
            return Task.FromResult("authenticated-new-identity");
        }, _ => { }, CancellationToken.None);
        Check(attempts.Count == 1 && attempts[0] == null && identity == "authenticated-new-identity",
            "Find iPhone for setup goes straight to authenticated discovery");
    }

    static void TestCompanionStatus()
    {
        Check(HotspotFeedback.CompanionStatus(true, false) == "" && HotspotFeedback.CompanionStatus(true, true) == "",
            "a verified direct link stays out of the main status line");
        Check(HotspotFeedback.CompanionStatus(false, false) == "Set up your iPhone in Settings → Link your iPhone." &&
            HotspotFeedback.CompanionStatus(false, true) == "" &&
            HotspotFeedback.Progress(HotspotStage.WaitingForCompanion) == "Trying to reach your iPhone…",
            "one-time setup refers to the guide and active progress keeps the approved text");
    }

    static void TestSettingsNavigation()
    {
        var opened = new List<string>();
        using var tray = SettingsNavigation.CreateTray((_, _) => opened.Add("connect"),
            () => opened.Add("open"), () => opened.Add("exit"));
        Check(tray.Items.Count == 4 && tray.Items[0].Text == "Connect" && tray.Items[1] is ToolStripSeparator &&
            tray.Items[2].Text == "Open TetherNest" && tray.Items[3].Text == "Exit",
            "tray shows Connect, a thin separator, Open TetherNest, and Exit in order");
        tray.Items[0].PerformClick();
        tray.Items[2].PerformClick();
        tray.Items[3].PerformClick();
        Check(opened.SequenceEqual(["connect", "open", "exit"]), "tray retains all three action handoffs");

        var home = new WifiProfile(Source, "Home");
        var unseen = new WifiProfile(Source, "Older saved Wi-Fi");
        var phone = new PhoneSettings(Dest, "Saved iPhone Wi-Fi");
        var preferences = new CompanionSettings(true, [home, unseen]);
        using var settings = new TetherNestSettingsPage(true, preferences, [home, new(Dest, phone.Profile)], phone, true,
            () => { opened.Add("wizard"); return Task.FromResult<PhoneSettings?>(null); },
            () => { opened.Add("bluetooth"); return Task.CompletedTask; }, () => opened.Add("diagnostics"));
        Check(Descendants(settings).OfType<Label>().Select(label => label.Text).ToHashSet().IsSupersetOf(
            ["Startup", "Wake recovery", "iPhone", "Advanced", "Current hotspot: Saved iPhone Wi-Fi", "Start TetherNest when I sign in", "Automatically recover internet on wake"]),
            "one Settings page identifies all sections and labels the actual saved hotspot");
        Check(settings.StartupEnabled && settings.WakeSettings.WakeEnabled &&
            settings.WakeSettings.Preferred.SequenceEqual([home, unseen]) &&
            Descendants(settings).OfType<CheckedListBox>().Single().Items.Cast<WifiProfile>().SequenceEqual([home]),
            "settings retain startup and wake preferences including temporarily unavailable profiles");
        var startup = Descendants(settings).OfType<CheckBox>().Single(box => box.AccessibleName == "Start TetherNest when I sign in");
        var settingsNetworks = Descendants(settings).OfType<CheckedListBox>().Single();
        bool startsClean = !settings.HasChanges;
        startup.Checked = false;
        bool startupDirty = settings.HasChanges && settings.StartupChanged && !settings.WakeSettingsChanged;
        startup.Checked = true;
        settingsNetworks.SetItemChecked(0, false);
        bool profilesDirty = settings.HasChanges && settings.WakeSettingsChanged && !settings.StartupChanged;
        settingsNetworks.SetItemChecked(0, true);
        Check(startsClean && startupDirty && profilesDirty && !settings.HasChanges,
            "Settings tracks unsaved Startup and Wi-Fi changes and recognizes reverted edits");
        Check(TetherNestSettingsPage.ReadPreferred([home, unseen], [home], []).SequenceEqual([unseen]),
            "changing a visible preference leaves unavailable saved preferences intact");
        opened.Clear();
        foreach (var label in new[] { "Link new iPhone…", "Bluetooth troubleshooting", "Connection diagnostics" })
        {
            var button = Descendants(settings).OfType<Button>().Single(b => b.Text == label);
            typeof(Control).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(button, [EventArgs.Empty]);
        }
        Check(opened.SequenceEqual(["wizard", "bluetooth", "diagnostics"]),
            "Settings opens the wizard directly and retains both Advanced actions");
        using var unlinked = new TetherNestSettingsPage(false, preferences, [home], null, false,
            () => Task.FromResult<PhoneSettings?>(null), () => Task.CompletedTask, () => { });
        Check(Descendants(unlinked).OfType<Button>().Any(button => button.Text == "Link your iPhone"),
            "unlinked Settings offers Link your iPhone");

        var writes = new List<string?>();
        const string path = @"C:\Users\Sample\TetherNest build\TetherNest.exe";
        SignInStartup.Apply(true, true, path, writes.Add);
        SignInStartup.Apply(false, false, path, writes.Add);
        Check(writes.Count == 0, "unchanged Startup does not write a registration");
        SignInStartup.Apply(false, true, path, writes.Add);
        SignInStartup.Apply(true, false, path, writes.Add);
        Check(SignInStartup.RunSubkey == @"Software\Microsoft\Windows\CurrentVersion\Run" &&
            SignInStartup.ValueName == "TetherNest" && writes.SequenceEqual([$"\"{path}\"", null]),
            "current-user startup uses a quoted app command and removes only its own registration");

        using var hotspot = new PhoneSetupForm([new(Dest, "Phone")], phone, saveSelection: false);
        using var legacy = new PhoneSetupForm([new(Dest, "Phone")], phone, legacyBluetooth: true, saveSelection: false);
        Check(Descendants(hotspot).OfType<Label>().Any(label => label.Text.StartsWith("1. Scan the QR code", StringComparison.Ordinal)) &&
            !Descendants(hotspot).OfType<CheckBox>().Any() &&
            Descendants(legacy).OfType<CheckBox>().Single().Text.Contains("allow Bluetooth to restart", StringComparison.Ordinal),
            "the wizard reuses the current Shortcut instructions while Advanced retains legacy restart consent");
    }

    static async Task TestPhoneSetupTransaction()
    {
        Check(FirstRunSetup.ShouldOffer(false, false, false, false) &&
            !FirstRunSetup.ShouldOffer(false, true, true, true) &&
            !FirstRunSetup.ShouldOffer(false, false, false, true) &&
            !FirstRunSetup.ShouldOffer(false, false, true, false) &&
            !FirstRunSetup.ShouldOffer(true, false, false, false),
            "automatic setup is offered once only for an unconfigured install and bypasses a verified link");
        var oldHotspot = new PhoneSettings(Source, "Old iPhone Wi-Fi");
        var newHotspot = new PhoneSettings(Dest, "New iPhone Wi-Fi");
        byte[] oldKey = Enumerable.Repeat((byte)7, 16).ToArray();
        byte[] newKey = Enumerable.Repeat((byte)9, 16).ToArray();
        string folder = Path.Combine(Path.GetTempPath(), "TetherNest-setup-test-" + Guid.NewGuid().ToString("N"));
        var store = new PhoneLinkStore(folder);
        try
        {
            store.Write(oldHotspot, oldKey, [1]);
            int verifications = 0;
            int commits = 0;
            using var draft = new PhoneLinkDraft(true, (_, _, _) =>
            {
                verifications++;
                return Task.FromResult("verified-new-test-identity");
            }, (hotspot, key, identity) =>
            {
                if (identity != "verified-new-test-identity")
                    throw new Exception("Unexpected identity in test commit.");
                store.Write(hotspot, key, [2]);
                commits++;
            });
            using var cancelWizard = new PhoneSetupWizard(oldHotspot, true, true, () => [],
                () => throw new Exception("No key access before confirmation."), draft);
            Check(Descendants(cancelWizard).OfType<Label>().Any(label => label.Text.Contains(oldHotspot.Profile)) &&
                Descendants(cancelWizard).OfType<Button>().Any(button => button.Text == "Replace iPhone setup"),
                "replacement names the present hotspot and requires explicit confirmation");
            try
            {
                await draft.VerifyAsync(newKey, _ => { }, CancellationToken.None);
                throw new Exception("Expected replacement confirmation to be required.");
            }
            catch (InvalidOperationException) { }
            using (var before = store.Read())
                Check(verifications == 0 && commits == 0 && before?.Hotspot == oldHotspot &&
                    before.Key.SequenceEqual(oldKey) && before.ProtectedIdentity.SequenceEqual(new byte[] { 1 }),
                    "cancel before replacement confirmation keeps the old hotspot, identity, and key");

            draft.ConfirmReplacement();
            await draft.VerifyAsync(newKey, _ => { }, CancellationToken.None);
            using (var during = store.Read())
                Check(verifications == 1 && commits == 0 && during?.Hotspot == oldHotspot &&
                    during.Key.SequenceEqual(oldKey) && during.ProtectedIdentity.SequenceEqual(new byte[] { 1 }),
                    "verification stays in the draft before the final hotspot save");
            using (var cancelled = new PhoneLinkDraft(true, (_, _, _) => Task.FromResult("abandoned"),
                (_, _, _) => throw new Exception("Abandoned replacement must never commit.")))
            {
                cancelled.ConfirmReplacement();
                await cancelled.VerifyAsync(newKey, _ => { }, CancellationToken.None);
            }
            using (var afterCancel = store.Read())
                Check(afterCancel?.Hotspot == oldHotspot && commits == 0,
                    "closing even after successful verification leaves the active phone in place");

            draft.Complete(newHotspot);
            using (var saved = store.Read())
                Check(commits == 1 && saved?.Hotspot == newHotspot && saved.Key.SequenceEqual(newKey) &&
                    saved.ProtectedIdentity.SequenceEqual(new byte[] { 2 }),
                    "one final save replaces the hotspot, protected identity, and key together");
            Throws(() => store.Write(oldHotspot, [], [1]), "invalid replacement data cannot overwrite the verified record");
            using var afterFailure = store.Read();
            Check(afterFailure?.Hotspot == newHotspot && afterFailure.Key.SequenceEqual(newKey), "failed replacement retains the active settings");

            using var initial = new PhoneLinkDraft(false, (_, _, _) => Task.FromResult("test"), (_, _, _) => { });
            using var install = new PhoneSetupWizard(null, false, false, () => [], () => [],
                initial);
            Check(Descendants(install).OfType<Label>().Any(label => label.Text.Contains("App Store listing is pending")) &&
                !Descendants(install).OfType<PictureBox>().Any() &&
                Descendants(install).OfType<Button>().Any(button => button.Text == "Continue"),
                "missing Companion install URL shows a continuable install screen without a Shortcut QR");
        }
        finally
        {
            File.Delete(Path.Combine(folder, "linked-phone.dpapi"));
            if (Directory.Exists(folder))
                Directory.Delete(folder);
        }
    }

    static void TestWindowsWifiHandoff()
    {
        System.Diagnostics.ProcessStartInfo? launch = null;
        WindowsWifiHandoff.Open(() => true, info => launch = info);
        Check(launch is { FileName: "ms-settings:network-wifi", UseShellExecute: true },
            "Wi-Fi selection opens the documented Windows Settings URI");
        launch = null;
        Throws(() => WindowsWifiHandoff.Open(() => false, info => launch = info),
            "unsafe sharing state rejects the Windows Wi-Fi handoff");
        Check(launch == null, "a rejected Wi-Fi handoff never launches a network selector");
    }

    static async Task TestDirectBleExchange()
    {
        var key = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();

        byte[] Sign(byte domain, byte[] packet)
        {
            var input = new byte[9];
            input[0] = domain;
            Array.Copy(packet, 0, input, 1, 8);
            var mac = System.Security.Cryptography.HMACSHA256.HashData(key, input);
            return packet.Take(8).Concat(mac.Take(12)).ToArray();
        }

        foreach (bool verifyOnly in new[] { true, false })
        {
            byte[]? reply = null;
            int writes = 0, reads = 0;
            await DirectBleExchange.Exchange(key, verifyOnly,
                (command, _) =>
                {
                    writes++;
                    Check(command.Length == 20 && command.SequenceEqual(Sign(verifyOnly ? (byte)3 : (byte)1, command)),
                        verifyOnly ? "link setup only writes an authenticated domain-3 request" :
                            "direct reset writes an authenticated domain-1 request");
                    reply = Sign(verifyOnly ? (byte)4 : (byte)2, command);
                    return Task.CompletedTask;
                }, _ =>
                {
                    reads++;
                    return Task.FromResult(reply!);
                }, CancellationToken.None);
            Check(writes == 1 && reads == 1,
                verifyOnly ? "link setup accepts the matching domain-4 receipt" :
                    "direct reset accepts the matching domain-2 receipt after one write");
        }

        int resetWrites = 0;
        byte[]? wrongReceipt = null;
        try
        {
            await DirectBleExchange.Exchange(key, false, (command, _) =>
            {
                resetWrites++;
                wrongReceipt = Sign(4, command);
                return Task.CompletedTask;
            }, _ => Task.FromResult(wrongReceipt!), CancellationToken.None);
            throw new Exception("Expected a reset receipt signed for the wrong domain to fail");
        }
        catch (InvalidOperationException e) when (e.Message.Contains("did not authenticate"))
        {
            Check(resetWrites == 1, "a wrong-domain receipt fails authentication without replaying the reset");
        }

        int uncertainWrites = 0, readsAfterTimeout = 0;
        try
        {
            await DirectBleExchange.Exchange(key, false, (_, _) =>
            {
                uncertainWrites++;
                return Task.FromCanceled(new CancellationToken(canceled: true));
            }, _ =>
            {
                readsAfterTimeout++;
                return Task.FromResult(new byte[20]);
            }, CancellationToken.None);
            throw new Exception("Expected the write timeout to propagate");
        }
        catch (OperationCanceledException)
        {
            Check(uncertainWrites == 1 && readsAfterTimeout == 0,
                "an uncertain reset write never submits a second request");
        }
    }

    sealed class FakeHotspot : IHotspotBackend
    {
        public string? Profile { get; set; } = "Office";
        public List<string> Calls { get; } = [];
        public int CompanionWaitSeconds { get; init; } = 8;
        public Func<CancellationToken, Task> Prepare { get; init; } = _ => Task.CompletedTask;
        public Func<CancellationToken, Task> Subscribe { get; init; } = _ => Task.CompletedTask;
        public Func<CancellationToken, Task> Send { get; init; } = _ => Task.CompletedTask;
        public Func<CancellationToken, Task<bool>> CheckInternet { get; init; } = _ => Task.FromResult(true);

        public Task<string?> Current(CancellationToken token)
        {
            Calls.Add("current");
            return Task.FromResult(Profile);
        }

        public Task<bool> Verify(CancellationToken token)
        {
            Calls.Add("verify");
            return CheckInternet(token);
        }

        public Task PrepareBluetooth(CancellationToken token)
        {
            Calls.Add("prepare");
            return Prepare(token);
        }

        public Task WaitForCompanion(CancellationToken token)
        {
            Calls.Add("subscribe");
            return Subscribe(token);
        }

        public Task SendReset(CancellationToken token)
        {
            Calls.Add("send");
            return Send(token);
        }

        public Task Join(string profile, CancellationToken token)
        {
            Calls.Add($"join {profile}");
            Profile = profile;
            return Task.CompletedTask;
        }
    }

    static void TestVisibleWifi()
    {
        Check(WifiNative.AvailableNetworkNativeSize==628,"native available-network structure matches Windows layout");
        var n=new VisibleWifi(Source,"0102","Nearby",null,60,true,false,true);
        var sorted=VisibleWifi.Sort([n,n with {Signal=90},n with {InterfaceId=Dest},n with {SsidKey="03",Name="Saved",Profile="actual-profile",Signal=20,Connected=true}]);
        Check(sorted.Length==3&&sorted[0].Connected,"nearby list merges same-radio duplicates while preserving radios and prioritizing connected network");
        Check(sorted.Single(x=>x.InterfaceId==Source&&x.SsidKey=="0102").Signal==90,"strongest duplicate signal wins");
        Check(sorted.Any(x=>x.Profile==null),"nearby networks are retained even without a saved profile");
    }
    static void TestWifiAssociation()
    {
        const int profileOffset = 8;
        const int ssidLengthOffset = 520;
        const int ssidOffset = 524;
        var native = new byte[ssidOffset + 32];
        var ssid = System.Text.Encoding.UTF8.GetBytes("Café Wi-Fi");
        System.Text.Encoding.Unicode.GetBytes("Saved profile alias").CopyTo(native, profileOffset);
        ssid.CopyTo(native, ssidOffset);
        var buffer = Marshal.AllocHGlobal(native.Length);
        try
        {
            Marshal.Copy(native, 0, buffer, native.Length);
            Marshal.WriteInt32(buffer, 1);
            Marshal.WriteInt32(buffer, ssidLengthOffset, ssid.Length);
            Check(WifiNative.ReadAssociation(buffer, (uint)native.Length) == new WifiAssociation("Saved profile alias", "Café Wi-Fi"),
                "native Wi-Fi association reads the connected SSID separately from its saved profile");
            Check(WifiNative.ReadAssociation(buffer, ssidOffset + 2) == new WifiAssociation("Saved profile alias", null),
                "the saved profile remains usable when the connected SSID bytes are unavailable");
            Marshal.WriteInt32(buffer, ssidLengthOffset, 33);
            Check(WifiNative.ReadAssociation(buffer, (uint)native.Length) == new WifiAssociation("Saved profile alias", null),
                "an out-of-range native SSID length leaves the known profile intact");
            Marshal.WriteInt32(buffer, 4);
            Check(WifiNative.ReadAssociation(buffer, (uint)native.Length) == null,
                "a disconnected interface does not expose stale association fields");
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    static void TestInternetSources()
    {
        var id=Guid.NewGuid();
        var adapter=new Adapter(id,"Wi-Fi","Radio",true,false,true,true,1000,true,"");
        var phone=new PhoneSettings(id,"Phone");
        var profiles=new Dictionary<Guid, WifiAssociation?>{{id,new("Home profile alias","Home")}};
        var choices=InternetSources.Build([adapter],profiles,phone);
        Check(choices.Any(x=>x.Key=="wifi")&&choices.Single(x=>x.IsPhone).Adapter==null,"disconnected phone remains selectable beside working Wi-Fi");
        Check(choices.Single(x => x.Key == "wifi").Label == "Wi-Fi · Home",
            "a connected Wi-Fi source shows the associated SSID with no connected suffix");
        var missingSsid = new Dictionary<Guid, WifiAssociation?> { [id] = new("Home profile alias", null) };
        Check(InternetSources.Build([adapter], missingSsid, phone).Single(x => x.Key == "wifi").Label == "Wi-Fi",
            "Wi-Fi with an unavailable SSID shows a compact connected fallback without the profile name");
        Check(InternetSources.Build([adapter with { Connected = false }], new Dictionary<Guid, WifiAssociation?>(), phone)
                .Single(x => x.Key == "wifi").Label == "Wi-Fi · Choose a network",
            "disconnected Wi-Fi offers Choose a network");
        using var picker=new ComboBox();int commits=0;
        picker.SelectionChangeCommitted+=(_,_)=>commits++;
        InternetSources.Refresh(picker, choices);
        picker.SelectedIndex = 1;
        InternetSources.Refresh(picker, choices);
        Check(picker.SelectedItem is InternetSource { Key: "wifi", Label: "Wi-Fi · Home" },
            "idle refresh corrects a stale iPhone selection even when the choices are unchanged");

        profiles[id] = new("Phone", "Phone hotspot SSID");
        choices = InternetSources.Build([adapter], profiles, phone);
        InternetSources.Refresh(picker, choices);
        Check(picker.SelectedItem is InternetSource { IsPhone: true, Label: "iPhone · Phone · connected" } &&
            choices.Single(x => x.Key == "wifi").Adapter == null,
            "an external switch to the hotspot displays its saved profile once");
        InternetSources.Refresh(picker, choices.Reverse().ToArray());
        Check(picker.SelectedItem is InternetSource { IsPhone: true },
            "an active iPhone selection survives refresh and item reordering");

        profiles[id] = new("Home profile alias", "Home");
        choices = InternetSources.Build([adapter], profiles, phone);
        InternetSources.Refresh(picker, choices);
        Check(picker.SelectedItem is InternetSource { Key: "wifi", Label: "Wi-Fi · Home" } &&
            picker.Items.Cast<InternetSource>().Any(x => x is { IsPhone: true, Adapter: null }) && commits == 0,
            "an external switch away from iPhone displays home Wi-Fi and leaves iPhone selectable without connecting");

        profiles[id] = new("Phone", "Phone hotspot SSID");
        choices = InternetSources.Build([adapter], profiles, phone);
        Check(InternetSources.Build([],new Dictionary<Guid, WifiAssociation?>(),phone).Single(x=>x.IsPhone).Adapter==null,"missing radio cannot be used for sharing but phone choice remains");
        Check(InternetSources.Build([],new Dictionary<Guid, WifiAssociation?>(),null).Single(x=>x.IsPhone).IsPhone,"first-run phone choice opens setup rather than disappearing");
        var ethernet=adapter with {Id=Guid.NewGuid(),Wifi=false,Ethernet=true,Name="USB Ethernet",Gateway=true};
        var destination=ethernet with {Id=Guid.NewGuid(),Name="Second Ethernet",Gateway=false};
        choices=InternetSources.Build([adapter,ethernet,destination],profiles,phone);
        Check(choices.Any(x=>x.Key=="wifi")&&choices.Count(x=>x.Key.StartsWith("ethernet:"))==2,"Wi-Fi and distinct Ethernet sources remain discoverable alongside iPhone");
        Check(InternetSources.CanSharePair(ethernet,destination),"sharing backend accepts Ethernet upstream with a distinct Ethernet output");
        Check(!InternetSources.CanSharePair(ethernet,ethernet)&&!InternetSources.CanSharePair(ethernet,adapter),"sharing backend rejects source-as-destination and unimplemented Wi-Fi output");
        var selected=choices.Single(x=>x.Adapter?.Id==ethernet.Id);
        InternetSources.Refresh(picker, choices);
        picker.SelectedItem = selected;
        InternetSources.Refresh(picker, choices.Reverse().ToArray());
        Check(picker.SelectedItem is InternetSource chosen && chosen.Key == selected.Key && commits == 0,
            "idle refresh preserves an explicitly selected connected Ethernet source");
        var connectedCable = InternetSources.Destinations([adapter, ethernet, destination], selected, phone).Single();
        Check(connectedCable.Id == destination.Id && connectedCable.ToString() == "Ethernet · Cable connected",
            "one Ethernet destination preserves its interface and shows Cable connected");
        var unpluggedPort = destination with { Id = Guid.NewGuid(), Name = "Dock Ethernet", Connected = false };
        var unpluggedCable = InternetSources.Destinations([adapter, ethernet, unpluggedPort], selected, phone).Single();
        Check(unpluggedCable.Id == unpluggedPort.Id && unpluggedCable.ToString() == "Ethernet · Plug in a cable",
            "one unplugged Ethernet destination preserves its interface and offers Plug in a cable");
        var ports = InternetSources.Destinations([adapter, ethernet, destination, unpluggedPort, destination], selected, phone);
        Check(ports.Select(p => p.ToString()).SequenceEqual(
                ["Ethernet · Second Ethernet · Cable connected", "Ethernet · Dock Ethernet · Plug in a cable"]),
            "multiple eligible Ethernet destinations show their distinct Windows names and cable status");
        using var cablePicker = new ComboBox();
        AdapterChoices.RefreshPicker(cablePicker, ports);
        cablePicker.SelectedIndex = 1;
        AdapterChoices.RefreshPicker(cablePicker, [unpluggedCable]);
        Check(cablePicker.SelectedItem is Adapter port && port.Id == unpluggedPort.Id &&
            port.ToString() == "Ethernet · Plug in a cable",
            "changing Ethernet labels keeps the selected interface when another port disappears");
        Check(InternetSources.Destinations([adapter,ethernet],choices.Single(x=>x.IsPhone),phone).Length==0,"destination list never offers an upstream gateway or unsupported Wi-Fi output");
        Check(InternetSources.Build([],new Dictionary<Guid, WifiAssociation?>(),phone).Select(x=>x.Key).SequenceEqual(["wifi","iphone","ethernet"]),"all three source types remain visible without hardware");
        var secondWifi=adapter with {Id=Guid.NewGuid()};profiles[id]=new("Home profile alias","Home");profiles[secondWifi.Id]=new("Work profile alias","Work");
        Check(InternetSources.Build([adapter,secondWifi],profiles,phone,secondWifi.Id).Single(x=>x.Key=="wifi").Adapter?.Id==secondWifi.Id,"explicit saved-network radio is preserved when multiple Wi-Fi radios are active");

    }
    static void TestSourceChoices()
    {
        var connected=new Adapter(Source,"Wi-Fi","Same radio",true,false,true,true,1000,true,"") {ConnectionClass="Built-in Wi-Fi"};
        var down=connected with {Id=Guid.NewGuid(),Name="Wi-Fi 2",Connected=false,Gateway=false};
        var hidden=down with {Id=Guid.NewGuid(),Name="Local Area Connection* 3"};
        var absent4=down with {Id=Guid.NewGuid(),Name="Wi-Fi 4"};
        var absent5=down with {Id=Guid.NewGuid(),Name="Wi-Fi 5"};
        Check(AdapterChoices.Sources([connected,down,hidden,absent4,absent5]).Length==1,
            "reported five-entry inventory yields only connected usable source");
        Check(AdapterChoices.Sources([connected,connected]).Length==1,"duplicate adapter identity is not repeated");
        Check(AdapterChoices.Sources([connected with {Physical=false}]).Length==0,"filter interfaces are not internet sources");
        Check(AdapterChoices.Sources([connected with {Gateway=false}]).Length==0,"connected source without IPv4 gateway is not offered for this milestone");
        var second=connected with {Id=Dest,Name="Second Wi-Fi",ConnectionClass="USB Wi-Fi"};
        var choices=AdapterChoices.Sources([second,connected]);
        Check(choices.Length==2,"distinct legitimate sources survive identical descriptions");
        Check(choices.Select(a=>a.ToString()).Distinct().Count()==2,"multiple real sources have friendly distinct labels");
        using var box=new ComboBox();
        AdapterChoices.RefreshPicker(box,choices);
        box.SelectedItem=choices.Single(a=>a.Id==Dest);
        for(int i=0;i<5;i++)AdapterChoices.RefreshPicker(box,AdapterChoices.Sources([connected,second]));
        Check(box.Items.Count==2&&((Adapter)box.SelectedItem!).Id==Dest,"repeated/reordered refresh preserves selection without accumulation");
        AdapterChoices.RefreshPicker(box,AdapterChoices.Sources([connected,second with {Addresses="changed"}]));
        Check(((Adapter)box.SelectedItem!).Id==Dest,"changed adapter details preserve selection by identity");
        AdapterChoices.RefreshPicker(box,AdapterChoices.Sources([connected]));
        Check(box.Items.Count==1&&((Adapter)box.SelectedItem!).Id==Source,"disappeared source falls back to remaining eligible source");
    }
    static async Task TestWifiConnection()
    {
        var b=new FakePhone();await WifiConnection.Connect(b,"work",_=>{},CancellationToken.None);
        Check(string.Join(",",b.Events)=="join:work,verify","ordinary Wi-Fi joins and verifies without touching Bluetooth");
        b=new(){Current="work"};await WifiConnection.Connect(b,"work",_=>{},CancellationToken.None);
        Check(string.Join(",",b.Events)=="verify","healthy existing Wi-Fi avoids unnecessary reconnect");
        b=new(){Internet=false};try{await WifiConnection.Connect(b,"work",_=>{},CancellationToken.None);}catch(InvalidOperationException){}
        Check(b.Current=="home"&&b.Events.Last()=="join:home","failed Wi-Fi verification restores previous source");
        b=new(){Internet=false,ExternalDuringVerify=true};try{await WifiConnection.Connect(b,"work",_=>{},CancellationToken.None);}catch(InvalidOperationException){}
        Check(b.Current=="external"&&!b.Events.Contains("join:home"),"external Wi-Fi selection is protected during failed switch");
        using var c=new CancellationTokenSource();c.Cancel();b=new();
        try{await WifiConnection.Connect(b,"work",_=>{},c.Token);}catch(OperationCanceledException){}
        Check(b.Events.Count==0,"cancelled Wi-Fi switch makes no network change");
        b=new(){Current=null,Internet=false};try{await WifiConnection.Connect(b,"work",_=>{},CancellationToken.None);}catch(InvalidOperationException){}
        Check(!b.Events.Contains("join:home"),"Wi-Fi failure without prior connection does not invent one");
        using var during=new CancellationTokenSource();b=new(){CancelDuringJoin=during};
        try{await WifiConnection.Connect(b,"work",_=>{},during.Token);}catch(OperationCanceledException){}
        Check(b.Current=="home"&&b.Events.Last()=="join:home","cancelling an in-flight Wi-Fi join restores previous network without reusing cancelled token");
    }
    static async Task TestPhoneConnection()
    {
        var b=new FakePhone();await PhoneConnection.Connect(b,"phone",_=>{},CancellationToken.None);
        Check(string.Join(",",b.Events)=="cycle,join:phone,verify","phone sequence cycles Bluetooth before joining and verifying");
        b=new(){Current="phone"};await PhoneConnection.Connect(b,"phone",_=>{},CancellationToken.None);
        Check(string.Join(",",b.Events)=="verify","healthy existing phone connection avoids disruptive restart");
        b=new(){Internet=false};try{await PhoneConnection.Connect(b,"phone",_=>{},CancellationToken.None);}catch(InvalidOperationException){}
        Check(b.Current=="home"&&b.Events.Last()=="join:home","failed internet check restores prior Wi-Fi");
        b=new(){CycleChange="external"};try{await PhoneConnection.Connect(b,"phone",_=>{},CancellationToken.None);}catch(InvalidOperationException){}
        Check(b.Current=="external"&&!b.Events.Any(e=>e.StartsWith("join:")),"external Wi-Fi change during Bluetooth cycle is preserved");
        b=new(){ExternalDuringVerify=true};try{await PhoneConnection.Connect(b,"phone",_=>{},CancellationToken.None);}catch(InvalidOperationException){}
        Check(b.Current=="external"&&!b.Events.Contains("join:home"),"failed verification never replaces an external Wi-Fi selection");
        b=new(){Current="phone",Internet=false,DisconnectOnCycle=true};try{await PhoneConnection.Connect(b,"phone",_=>{},CancellationToken.None);}catch(InvalidOperationException){}
        Check(b.Events.Contains("join:phone"),"resetting an unhealthy current hotspot permits its expected disconnect");
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();b=new();
        try{await PhoneConnection.Connect(b,"phone",_=>{},cancelled.Token);}catch(OperationCanceledException){}
        Check(b.Events.Count==0,"cancelled phone operation does not touch network or radio");
        b=new(){FailJoin=true};try{await PhoneConnection.Connect(b,"phone",_=>{},CancellationToken.None);}catch(InvalidOperationException){}
        Check(b.Current=="home","partially failed join restores previous Wi-Fi");
        b=new(){Current=null,Internet=false};try{await PhoneConnection.Connect(b,"phone",_=>{},CancellationToken.None);}catch(InvalidOperationException){}
        Check(!b.Events.Contains("join:home"),"no previous Wi-Fi does not invent a restore target");
    }
    sealed class FakePhone:IPhoneConnectionBackend
    {
        public string? Current="home",CycleChange;
        public bool Internet=true,ExternalDuringVerify,FailJoin,DisconnectOnCycle;
        public CancellationTokenSource? CancelDuringJoin;
        public List<string> Events=new();
        public string? CurrentProfile()=>Current;
        public Task CycleBluetooth(CancellationToken token){Events.Add("cycle");if(DisconnectOnCycle)Current=null;if(CycleChange!=null)Current=CycleChange;return Task.CompletedTask;}
        public Task Join(string profile,CancellationToken token){Events.Add("join:"+profile);Current=profile;CancelDuringJoin?.Cancel();token.ThrowIfCancellationRequested();if(FailJoin&&profile=="phone")throw new InvalidOperationException("Join failed");return Task.CompletedTask;}
        public Task<bool> VerifyInternet(CancellationToken token){Events.Add("verify");if(ExternalDuringVerify){Current="external";return Task.FromResult(false);}return Task.FromResult(Internet);}
    }
    static void TestAutomaticRestoration()
    {
        var state=new AddressSettings(true,false,"DHCP|dns",false);
        int address=0,dns=0;
        AutomaticAddressRestoration.Restore(()=>state,
            ()=>throw new Exception("DHCP is already enabled"),()=>dns++);
        Check(dns==1,"already enabled DHCP does not prevent DNS restoration");
        state=new(true,true,"DHCP|",false);dns=0;
        AutomaticAddressRestoration.Restore(()=>state,()=>address++,()=>dns++);
        Check(address==0&&dns==0,"automatic configuration needs no redundant netsh writes");
        state=new(false,false,"STATIC",false);
        AutomaticAddressRestoration.Restore(()=>state,
            ()=>{address++;state=new(true,true,"DHCP|",false);},()=>dns++);
        Check(address==1&&dns==0,"address restoration re-reads DNS changed by Windows");
        Throws(()=>AutomaticAddressRestoration.Restore(()=>null,()=>address++,()=>dns++),
            "missing adapter fails before configuration writes");
        Check(address==1&&dns==0,"missing adapter causes no restoration commands");
    }
    static void TestSession()
    {
        var b=new FakeBackend(); var j=new FakeJournal(); var session=new SharingSession(b,j);
        Check(session.State=="idle" && b.Writes==0,"new session is idle and nonmutating");
        Check(session.Start(Source,Dest)=="sharing" && j.Exists,"start journals and owns configured pair");
        Check(j.Last is { MutationPending:false, Phase:"sharing" },"settled state is journaled");
        Throws(()=>session.Start(Source,Dest),"duplicate Start rejected");
        Check(session.Stop()=="idle" && !j.Exists && b.Automatic,"Stop restores automatic addressing and clears verified journal");
        int writes=b.Writes; session.Stop(); Check(b.Writes==writes,"repeated Stop is idempotent");
        b.Roles[Source]=0;b.Roles[Dest]=1;
        session=new(b,j); writes=b.Writes;
        Check(session.Start(Source,Dest)=="existing" && !j.Exists,"matching existing sharing is observed");
        session.Stop(); Check(b.Writes==writes && b.Roles.Count==2,"Stop leaves existing sharing untouched");
        b=new(); j=new(); b.Roles[Guid.NewGuid()]=0; session=new(b,j);
        Throws(()=>session.Start(Source,Dest),"unrelated sharing rejected"); Check(b.Writes==0&&!j.Exists,"conflict does not mutate or journal");
        b=new(){Automatic=false};j=new();session=new(b,j);
        Throws(()=>session.Start(Source,Dest),"custom destination configuration rejected");
        b=new();j=new(){FailSave=true};session=new(b,j);
        Throws(()=>session.Start(Source,Dest),"journal failure prevents start");Check(b.Writes==0,"no network writes before durable journal");
        b=new(){FailBefore="enable-source"};j=new();session=new(b,j);
        Throws(()=>session.Start(Source,Dest),"failure before first network change is safe");
        Check(!j.Exists&&b.Writes==0,"no-op failed start leaves no recovery debt");
        b=new(){FailVerify=true};j=new();session=new(b,j);
        Throws(()=>session.Start(Source,Dest),"missing start postcondition triggers rollback");
        Check(!j.Exists&&b.Automatic&&b.Roles.Count==0,"failed verification restores baseline");
        b=new(){FailBefore="enable-cable"};j=new();session=new(b,j);
        Throws(()=>session.Start(Source,Dest),"failed private sharing triggers rollback");
        Check(!j.Exists && b.Roles.Count==0 && b.Automatic,"partial source sharing restored");
        b=new(){FailAfter="enable-cable"};j=new();session=new(b,j);
        Throws(()=>session.Start(Source,Dest),"ambiguous interrupted mutation reports recovery");
        Check(j.Exists && j.Last!.MutationPending,"unknown side effects retain journal");
        b=new();j=new();session=new(b,j);session.Start(Source,Dest);
        b.FailBefore="disable-cable";
        Throws(()=>session.Stop(),"failed Stop leaves recovery pending");
        Check(j.Exists,"failed restore keeps journal");
        b.FailBefore=null;
        new SharingSession(b,j).Stop();Check(!j.Exists&&b.Automatic,"fresh engine recovers known state");
        b=new();j=new();session=new(b,j);session.Start(Source,Dest);
        b.FailBefore="automatic";
        Throws(()=>session.Stop(),"automatic-address restore failure remains pending");
        Check(j.Exists&&b.Roles.Count==0,"journal survives IP restoration failure");
        new SharingSession(b,j).Stop();
        Check(!j.Exists&&b.Automatic,"retry completes address restoration");
        b=new();j=new();session=new(b,j);session.Start(Source,Dest);
        b.External=true;writes=b.Writes;
        Throws(()=>session.Stop(),"external address changes protected");
        Check(b.Writes==writes&&j.Exists,"external conflict leaves settings untouched");
        b=new();j=new();session=new(b,j);session.Start(Source,Dest);
        b.Roles[Guid.NewGuid()]=0;writes=b.Writes;
        Throws(()=>session.Stop(),"external sharing changes protected");Check(b.Writes==writes,"no writes over external sharing");
        b=new();j=new();session=new(b,j);session.Start(Source,Dest);b.Missing=true;
        Throws(()=>session.Stop(),"missing adapter keeps recovery pending");Check(j.Exists,"missing adapter journal retained");
        b.Missing=false;session.Stop();Check(!j.Exists,"reconnected adapter can be restored");
        b=new();j=new();session=new(b,j);session.Start(Source,Dest);b.Connected=false;
        Check(session.Check()=="idle"&&!j.Exists,"link loss stops owned sharing");
        var t=new SessionTraffic();t.Update(Dest,100,200);t.Update(Dest,140,260);
        Check(t.Received==40&&t.Sent==60,"session totals use destination deltas");
        t.Update(Dest,1,2);t.Update(Dest,11,22);
        Check(t.Received==50&&t.Sent==80,"counter reset avoids negative or inflated total");
        t.Gap();t.Update(Dest,10000,20000);
        Check(t.Received==50&&t.Sent==80,"missing samples rebaseline without invented traffic");
    }
    sealed class FakeJournal:IJournal
    {
        public JournalRecord? Last;
        public bool FailSave;
        public bool Exists=>Last!=null;
        public JournalRecord Load()=>Last??throw new InvalidOperationException("Missing journal");
        public void Save(JournalRecord r) { if(FailSave)throw new InvalidOperationException("Disk full");Last=r; }
        public void Clear()=>Last=null;
    }
    sealed class FakeBackend:ISharingBackend
    {
        public Dictionary<Guid,int> Roles=new();
        public bool Automatic=true,External,Missing,Connected=true,FailVerify;
        public string? FailBefore,FailAfter;
        public int Writes;
        public void ValidatePair(Guid s,Guid d) {if(s==d||!Connected)throw new InvalidOperationException("Invalid pair");}
        public Snapshot Read(Guid d)=>new(new(Roles),Missing?null:new(Automatic,true,External?"external":Automatic?"DHCP":"STATIC",false));
        void Write(string stage,Action a) {
            if(FailBefore==stage){FailBefore=null;throw new InvalidOperationException("Before "+stage);}
            Writes++;a();
            if(FailAfter==stage){FailAfter=null;throw new InvalidOperationException("After "+stage);}
        }
        public void Enable(Guid id,int role)=>Write(role==0?"enable-source":"enable-cable",()=>{Roles[id]=role;if(role==1)Automatic=false;});
        public void Disable(Guid id)=>Write(id==Dest?"disable-cable":"disable-source",()=>Roles.Remove(id));
        public void RestoreAutomatic(Guid d)=>Write("automatic",()=>Automatic=true);
        public void VerifyStarted(Guid s,Guid d) {if(FailVerify||Roles.Count!=2)throw new InvalidOperationException("Not started");}
        public bool PairConnected(Guid s,Guid d)=>Connected;
    }
}
