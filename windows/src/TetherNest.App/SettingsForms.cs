using System.Diagnostics;
using System.Security.Cryptography;

namespace TetherNest;

internal static class SettingsNavigation
{

    internal static ContextMenuStrip CreateTray(EventHandler connect, Action open, Action exit)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Connect", null, connect);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Open TetherNest", null, (_, _) => open());
        menu.Items.Add("Exit", null, (_, _) => exit());
        return menu;
    }

    internal static void StyleDialog(Form form, string title, Size size)
    {
        form.AutoScaleDimensions = new SizeF(96, 96);
        form.AutoScaleMode = AutoScaleMode.Dpi;
        form.Font = new Font("Segoe UI", 10);
        form.Text = "TetherNest · " + title;
        form.ClientSize = size;
        form.StartPosition = FormStartPosition.CenterParent;
        form.BackColor = Color.FromArgb(18, 25, 36);
        form.ForeColor = Color.FromArgb(235, 241, 247);
        form.MinimizeBox = form.MaximizeBox = false;
    }
}

internal static class WindowsWifiHandoff
{
    internal const string SettingsUri = "ms-settings:network-wifi";

    internal static void Open(Func<bool> canChangeNetwork, Action<ProcessStartInfo> launch)
    {
        if (!canChangeNetwork())
            throw new InvalidOperationException("Stop sharing and restore its settings before changing Wi-Fi.");
        launch(new ProcessStartInfo(SettingsUri) { UseShellExecute = true });
    }
}

internal sealed class TetherNestSettingsPage : UserControl
{
    private const int PreferredNetworkRows = 3;
    private CompanionSettings prior;
    private readonly bool originalStartup;
    private readonly RoundedButton back = CreateButton("←");
    private readonly Label saveError = new() { AutoSize = true, Visible = false, ForeColor = Color.FromArgb(255, 179, 162) };
    private bool sizingContent;
    private readonly WifiProfile[] profiles;
    private readonly Panel viewport = new() { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
    private readonly FlowLayoutPanel layout = new()
    {
        Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12, 8, 12, 6), Margin = Padding.Empty
    };
    private readonly FlowLayoutPanel topOptions = CreateRow();
    private readonly FlowLayoutPanel columns = CreateRow();
    private readonly FlowLayoutPanel deviceOptions = CreateColumn();
    private readonly FlowLayoutPanel wakeOptions = CreateColumn();
    private readonly FlowLayoutPanel footer = new()
    {
        Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Padding = new Padding(12, 4, 12, 5), Margin = Padding.Empty
    };
    private readonly CheckedListBox networks = new() { IntegralHeight = false, CheckOnClick = true, HorizontalScrollbar = true,
        BackColor = Color.FromArgb(25, 35, 49), ForeColor = Color.White, BorderStyle = BorderStyle.None };
    private readonly CheckBox wake = new() { AutoSize = true, AccessibleName = "Automatically recover internet on wake" };
    private readonly CheckBox startup = new() { AutoSize = true, AccessibleName = "Start TetherNest when I sign in" };
    private readonly Label startupHeading = CreateHeading("Startup", first: true);
    private readonly FlowLayoutPanel startupToggle;
    private readonly FlowLayoutPanel wakeToggle;
    private readonly Label hotspot = new() { AutoSize = true };
    private readonly Button link = CreateButton("Link your iPhone");
    private WifiProfile[] displayedProfiles = [];
    internal bool StartupEnabled => startup.Checked;
    internal bool OriginalStartup => originalStartup;
    internal bool StartupChanged => StartupEnabled != originalStartup;
    internal CompanionSettings WakeSettings => new(wake.Checked,
        ReadPreferred(prior.Preferred, displayedProfiles, networks.CheckedItems.Cast<WifiProfile>()));
    internal bool WakeSettingsChanged => wake.Checked != prior.WakeEnabled ||
        !prior.Preferred.ToHashSet().SetEquals(WakeSettings.Preferred);
    internal bool HasChanges => StartupChanged || WakeSettingsChanged;
    internal event EventHandler? BackRequested;
    internal event EventHandler? SaveRequested;
    internal event EventHandler? CancelRequested;

    internal TetherNestSettingsPage(bool startupEnabled, CompanionSettings prior, WifiProfile[] profiles, PhoneSettings? phone,
        bool isLinked, Func<Task<PhoneSettings?>> linkPhone, Func<Task> troubleshoot, Action showDiagnostics)
    {
        this.prior = prior;
        this.profiles = profiles;
        originalStartup = startupEnabled;
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9);
        Dock = DockStyle.Fill;
        Margin = Padding.Empty;
        var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        frame.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var header = CreateRow();
        header.Padding = new Padding(12, 10, 12, 8);
        back.AccessibleName = "Back to connections";
        back.Size = new Size(34, 28);
        back.Margin = new Padding(0, 0, 9, 0);
        back.Click += (_, _) => BackRequested?.Invoke(this, EventArgs.Empty);
        var heading = new Label { Text = "Settings", AutoSize = true, Margin = Padding.Empty, Anchor = AnchorStyles.Left,
            Font = new Font("Segoe UI Semibold", 16) };
        header.Controls.AddRange([back, heading]);
        startupToggle = CreateToggle(startup);
        wakeToggle = CreateToggle(wake);
        startupHeading.Margin = new Padding(0, 0, LogicalToDeviceUnits(8), 0);
        topOptions.Margin = new Padding(0, 0, 0, 5);
        topOptions.Controls.AddRange([startupHeading, startupToggle]);
        columns.Controls.AddRange([deviceOptions, wakeOptions]);
        layout.Controls.AddRange([topOptions, columns]);
        viewport.Controls.Add(layout);
        frame.Controls.Add(header, 0, 0);
        frame.Controls.Add(viewport, 0, 1);
        saveError.Margin = new Padding(12, 2, 12, 0);
        frame.Controls.Add(saveError, 0, 2);
        frame.Controls.Add(footer, 0, 3);
        Controls.Add(frame);
        viewport.ClientSizeChanged += (_, _) => FitContent();

        startup.Checked = startupEnabled;
        deviceOptions.Controls.Add(CreateHeading("iPhone", first: true));
        Add(deviceOptions, hotspot);
        Add(deviceOptions, link);
        UpdatePhone(phone, isLinked, prior.Preferred);
        link.Click += async (_, _) =>
        {
            if (await linkPhone() is { } updated && !IsDisposed)
                UpdatePhone(updated, true, WakeSettings.Preferred);
        };
        deviceOptions.Controls.Add(CreateHeading("Advanced"));
        var bluetooth = CreateButton("Bluetooth troubleshooting");
        bluetooth.Click += async (_, _) => await troubleshoot();
        Add(deviceOptions, bluetooth);
        var diagnostics = CreateButton("Connection diagnostics");
        diagnostics.Click += (_, _) => showDiagnostics();
        Add(deviceOptions, diagnostics);
        wakeOptions.Controls.Add(CreateHeading("Wake recovery", first: true));
        wake.Checked = prior.WakeEnabled;
        Add(wakeOptions, wakeToggle);
        Add(wakeOptions, new Label { Text = "Preferred Wi-Fi networks (checked networks are tried first on wake)", AutoSize = true });
        Add(wakeOptions, networks);

        var save = CreateButton("Save");
        save.Size = new Size(82, 28);
        save.Click += (_, _) => SaveRequested?.Invoke(this, EventArgs.Empty);
        var cancel = CreateButton("Cancel");
        cancel.Size = new Size(82, 28);
        cancel.Click += (_, _) => CancelRequested?.Invoke(this, EventArgs.Empty);
        footer.Controls.AddRange([save, cancel]);
        ResumeLayout();
    }

    internal void FocusBack() => back.Focus();

    internal void AcknowledgeWakeSave(CompanionSettings preferences) => prior = preferences;

    internal void ShowSaveError(string message)
    {
        saveError.MaximumSize = new Size(Math.Max(1, ClientSize.Width - saveError.Margin.Horizontal), 0);
        saveError.Text = message;
        saveError.Visible = true;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != Keys.Escape)
            return base.ProcessCmdKey(ref msg, keyData);
        BackRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }
    private static FlowLayoutPanel CreateRow() => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty
    };

    private static FlowLayoutPanel CreateToggle(CheckBox checkBox)
    {
        var row = CreateRow();
        checkBox.Margin = new Padding(0, 2, 3, 0);
        var label = new Label { Text = checkBox.AccessibleName, AutoSize = true,
            Margin = Padding.Empty, UseMnemonic = false };
        label.Click += (_, _) => { checkBox.Focus(); checkBox.Checked = !checkBox.Checked; };
        row.Controls.AddRange([checkBox, label]);
        return row;
    }

    private static FlowLayoutPanel CreateColumn() => new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty
    };

    private static RoundedButton CreateButton(string text) => new()
    {
        Text = text, BackColor = Color.FromArgb(39, 57, 77),
        ForeColor = Color.White, Padding = new Padding(6, 0, 6, 0)
    };

    private static Label CreateHeading(string text, bool first = false) => new()
    {
        Text = text, AutoSize = true, Font = new Font("Segoe UI Semibold", 11),
        Margin = new Padding(0, first ? 0 : 5, 0, 1)
    };

    private static void Add(FlowLayoutPanel column, Control control)
    {
        control.Margin = new Padding(0, 0, 0, 2);
        column.Controls.Add(control);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        FitContent();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        FitContent();
    }

    private void FitContent()
    {
        if (!IsHandleCreated || sizingContent || viewport.ClientSize.Width <= 1)
            return;

        sizingContent = true;
        try
        {
            networks.Height = PreferredNetworkRows * networks.ItemHeight;
            saveError.MaximumSize = new Size(Math.Max(1, ClientSize.Width - saveError.Margin.Horizontal), 0);
            // A newly visible scrollbar can shrink the usable width during layout.
            int width = viewport.ClientSize.Width;
            SetContentWidth(width);
            viewport.PerformLayout();
            if (viewport.ClientSize.Width != width)
                SetContentWidth(viewport.ClientSize.Width);
        }
        finally { sizingContent = false; }
    }
    private void SetContentWidth(int viewportWidth)
    {
        int inside = Math.Max(1, viewportWidth - layout.Padding.Horizontal);
        int gap = LogicalToDeviceUnits(9);
        int deviceWidth = deviceOptions.Controls.OfType<Button>().Max(button => ButtonSize(button).Width);
        bool sideBySide = inside >= LogicalToDeviceUnits(300) && (inside - gap) / 2 >= deviceWidth;
        int headingWidth = startupHeading.GetPreferredSize(Size.Empty).Width + startupHeading.Margin.Horizontal;
        bool startupInline = inside - headingWidth >= LogicalToDeviceUnits(190);
        topOptions.FlowDirection = startupInline ? FlowDirection.LeftToRight : FlowDirection.TopDown;
        SizeToggle(startupToggle, startup, startupInline ? inside - headingWidth : inside);
        columns.FlowDirection = sideBySide ? FlowDirection.LeftToRight : FlowDirection.TopDown;
        deviceOptions.Margin = sideBySide ? new Padding(0, 0, gap, 0) : new Padding(0, 0, 0, gap);
        int left = sideBySide ? (inside - gap) / 2 : inside;
        int right = sideBySide ? inside - gap - left : inside;
        SetColumnWidth(deviceOptions, left);
        SetColumnWidth(wakeOptions, right);
        SizeToggle(wakeToggle, wake, right);
        networks.Width = right;
    }

    private static void SizeToggle(FlowLayoutPanel row, CheckBox checkBox, int width)
    {
        int inputWidth = checkBox.GetPreferredSize(Size.Empty).Width + checkBox.Margin.Horizontal;
        row.Controls.OfType<Label>().Single().MaximumSize = new Size(Math.Max(1, width - inputWidth), 0);
    }

    private Size ButtonSize(Button button)
    {
        var text = TextRenderer.MeasureText(button.Text, button.Font);
        return new Size(text.Width + LogicalToDeviceUnits(18), Math.Max(LogicalToDeviceUnits(28), text.Height + LogicalToDeviceUnits(6)));
    }

    private void SetColumnWidth(FlowLayoutPanel column, int width)
    {
        column.MinimumSize = Size.Empty;
        column.MaximumSize = new Size(width, 0);
        column.MinimumSize = new Size(width, 0);
        foreach (Control control in column.Controls)
        {
            if (control is Button button)
            {
                var size = ButtonSize(button);
                button.Size = new Size(Math.Min(width, size.Width), size.Height);
            }
            else if (control is Label or CheckBox)
                control.MaximumSize = new Size(width, 0);
        }
    }

    internal static WifiProfile[] ReadPreferred(IEnumerable<WifiProfile> prior, IEnumerable<WifiProfile> displayed,
        IEnumerable<WifiProfile> selected) =>
        selected.Concat(prior.Except(displayed)).Distinct().ToArray();

    private void UpdatePhone(PhoneSettings? phone, bool isLinked, WifiProfile[] selected)
    {
        hotspot.Text = phone == null ? (isLinked ? "iPhone linked · no hotspot saved" : "No iPhone linked") :
            $"Current hotspot: {phone.Profile}";
        link.Text = isLinked ? "Link new iPhone…" : "Link your iPhone";
        displayedProfiles = profiles.Where(p => phone == null || p.InterfaceId != phone.InterfaceId ||
            p.Name != phone.Profile).ToArray();
        networks.Items.Clear();
        foreach (var profile in displayedProfiles)
            networks.Items.Add(profile, selected.Contains(profile));
        networks.HorizontalExtent = displayedProfiles
            .Select(profile => TextRenderer.MeasureText(profile.Name, networks.Font).Width + LogicalToDeviceUnits(20))
            .DefaultIfEmpty(0).Max();
        FitContent();
    }
}

internal enum LegacyBluetoothAction { None, Listener, RestartOrRestore }

internal sealed class IPhoneLinkForm : Form
{
    internal bool KeyChanged { get; private set; }
    internal LegacyBluetoothAction LegacyAction { get; private set; }

    internal IPhoneLinkForm(bool troubleshooting, bool hotspotReady, bool keySaved, bool linkSaved, bool restorePending,
        Func<IWin32Window, bool, bool> configureHotspot,
        Func<bool, Action<string>, CancellationToken, Task> verifyLink)
    {
        SettingsNavigation.StyleDialog(this, troubleshooting ? "Bluetooth troubleshooting" : "Link your iPhone",
            new Size(530, troubleshooting ? 470 : 325));
        var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown,
            WrapContents = false, AutoScroll = true, Padding = new Padding(20) };
        Controls.Add(layout);

        Label AddText(string text)
        {
            var label = new Label { Text = text, AutoSize = true, MaximumSize = new Size(480, 0),
                Margin = new Padding(0, 0, 0, 8) };
            layout.Controls.Add(label);
            return label;
        }
        Button AddButton(string text, Action click)
        {
            var button = new RoundedButton { Text = text, AutoSize = true, MinimumSize = new Size(0, 34), BackColor = Color.FromArgb(39, 57, 77),
                Padding = new Padding(7, 0, 7, 0), Margin = new Padding(0, 0, 0, 8) };
            button.Click += (_, _) => click();
            layout.Controls.Add(button);
            return button;
        }

        Button? setup = null;
        TextBox? key = null;
        Button? replace = null;
        Label? status = null;
        CancellationTokenSource? attempt = null;
        var actions = new List<Button>();
        var legacy = new List<Button>();
        if (!troubleshooting)
        {
            AddText("1. Set up the Shortcut and saved hotspot Wi-Fi.");
            setup = AddButton("Shortcut and hotspot setup", () =>
            {
                if (configureHotspot(this, false))
                {
                    hotspotReady = true;
                    UpdateButtons();
                }
            });
            AddText("2. Link TetherNest Companion over Bluetooth.");
        }

        if (troubleshooting || !keySaved)
        {
            AddText(troubleshooting ? "Pairing code replacement (32 hexadecimal characters)" :
                "Enter the 32-character Companion pairing code for this Windows user.");
            key = new TextBox { UseSystemPasswordChar = true, MaxLength = 64, Width = 400,
                Margin = new Padding(0, 0, 0, 8), AccessibleName = "Companion pairing code" };
            layout.Controls.Add(key);
        }

        bool SaveCode()
        {
            try
            {
                CompanionSettings.SavePairingCode(key?.Text ?? "");
                keySaved = true;
                KeyChanged = true;
                key?.Clear();
                return true;
            }
            catch (Exception e)
            {
                status!.Text = e is InvalidOperationException ? e.Message : "Could not save the Companion pairing code.";
                return false;
            }
        }

        if (troubleshooting)
            replace = AddButton("Replace pairing code", () =>
            {
                if (SaveCode())
                    status!.Text = "Pairing code saved. Verify iPhone link to check it.";
                UpdateButtons();
            });

        async Task LinkAsync(bool discover)
        {
            if (attempt != null || (!troubleshooting && !hotspotReady))
                return;
            if (!keySaved && (troubleshooting || !SaveCode()))
            {
                if (troubleshooting)
                    status!.Text = "Save a Companion pairing code before checking the link.";
                return;
            }

            using var cancellation = new CancellationTokenSource();
            attempt = cancellation;
            UpdateButtons();
            try
            {
                await verifyLink(discover, message => { if (!IsDisposed) status!.Text = message; }, cancellation.Token);
                if (!IsDisposed)
                    status!.Text = "iPhone link verified and saved.";
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed && !cancellation.IsCancellationRequested)
                    status!.Text = "iPhone link verification timed out.";
            }
            catch (Exception e)
            {
                if (!IsDisposed)
                    status!.Text = e is InvalidOperationException ? e.Message :
                        $"Could not verify and save the iPhone link (0x{e.HResult:X8}).";
            }
            finally
            {
                attempt = null;
                if (!IsDisposed)
                    UpdateButtons();
            }
        }

        if (troubleshooting)
            actions.Add(AddButton(HotspotFeedback.VerifyLinkAction, async () => await LinkAsync(false)));
        actions.Add(AddButton(troubleshooting ? HotspotFeedback.FindPhoneAction : "Link iPhone over Bluetooth",
            async () => await LinkAsync(true)));

        status = AddText(linkSaved ? "Direct iPhone link saved." :
            troubleshooting ? "Check the saved link or look for your iPhone nearby." : "");

        if (troubleshooting)
        {
            var older = AddButton("Connect using older Bluetooth listener", () => EndWith(LegacyBluetoothAction.Listener));
            legacy.Add(older);
            legacy.Add(AddButton("Legacy iPhone setup", () => configureHotspot(this, true)));
            legacy.Add(AddButton(restorePending ? "Restore Bluetooth" : "Restart Bluetooth and connect",
                () => EndWith(LegacyBluetoothAction.RestartOrRestore)));
        }

        void EndWith(LegacyBluetoothAction action)
        {
            LegacyAction = action;
            DialogResult = DialogResult.OK;
        }

        void UpdateButtons()
        {
            bool available = attempt == null;
            if (setup != null)
                setup.Enabled = available;
            if (replace != null)
                replace.Enabled = available;
            if (key != null)
                key.Enabled = available;
            foreach (var button in actions)
                button.Enabled = available && (troubleshooting ? keySaved : hotspotReady);
            foreach (var button in legacy)
                button.Enabled = available;
        }

        FormClosing += (_, _) => attempt?.Cancel();
        FormClosed += (_, _) => key?.Clear();
        UpdateButtons();
    }
}

public sealed partial class MainForm
{
    private TetherNestSettingsPage? settingsPage;
    private bool resolvingSettings;

    private void ConfigureSettings()
    {
        if (settingsPage != null)
        {
            settingsPage.FocusBack();
            return;
        }
        if (busy || selectingSource || closing || exitRequested || connectionCoordinator.IsRunning)
            return;
        try
        {
            var page = new TetherNestSettingsPage(SignInStartup.IsRegistered(), companionSettings, ReadSettingsProfiles(),
                phoneSettings, DirectPhoneLink.IsSaved, LinkFromSettings, TroubleshootFromSettings, () => ShowDetails(this));
            page.BackRequested += (_, _) => LeaveSettings();
            page.SaveRequested += (_, _) => { if (SaveSettings(page)) CloseSettings(); };
            page.CancelRequested += (_, _) => CloseSettings();
            settingsPage = page;
            contentHost.Controls.Add(page);
            page.BringToFront();
            connectionPane.Hide();
            page.FocusBack();
        }
        catch (Exception e)
        {
            lastMessage = CompanionStartupMessage(e);
            UpdateControls();
        }
    }

    private bool LeaveSettings(bool exiting = false)
    {
        if (resolvingSettings || (settingsPage != null && selectingSource))
            return false;
        if (settingsPage is not { } page)
            return true;
        if (page.HasChanges)
        {
            resolvingSettings = true;
            try
            {
                if (!Visible)
                    ShowFromTray();
                var answer = MessageBox.Show(this, exiting ? "Save changes before exiting?" : "Save changes before going back?",
                    "Unsaved Settings", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
                if (answer != DialogResult.No && (answer != DialogResult.Yes || !SaveSettings(page)))
                    return false;
            }
            finally { resolvingSettings = false; }
        }

        CloseSettings();
        return true;
    }

    private bool SaveSettings(TetherNestSettingsPage page)
    {
        try
        {
            if (page.WakeSettingsChanged)
            {
                var preferences = page.WakeSettings;
                preferences.Save();
                companionSettings = preferences;
                companionStartupError = null;
                page.AcknowledgeWakeSave(preferences);
            }
            if (page.StartupChanged)
                SignInStartup.Save(page.OriginalStartup, page.StartupEnabled);
            return true;
        }
        catch (Exception e)
        {
            page.ShowSaveError(CompanionStartupMessage(e));
            return false;
        }
    }

    private void CloseSettings()
    {
        if (settingsPage is not { } page)
            return;
        settingsPage = null;
        connectionPane.Show();
        page.Dispose();
        UpdateControls();
        SelectNextControl(connectionPane, true, true, true, true);
    }

    private async Task<PhoneSettings?> LinkFromSettings()
    {
        var previous = phoneSettings;
        await ConfigureIPhoneLink();
        return ReferenceEquals(previous, phoneSettings) ? null : phoneSettings;
    }

    private async Task TroubleshootFromSettings()
    {
        if (busy || selectingSource || closing || exitRequested || connectionCoordinator.IsRunning)
            return;
        selectingSource = true;
        UpdateControls();
        bool keyChanged = false;
        LegacyBluetoothAction legacy = LegacyBluetoothAction.None;
        try { legacy = ShowBluetoothTroubleshooting(this, ref keyChanged); }
        catch (Exception e) { lastMessage = CompanionStartupMessage(e); }
        finally
        {
            if (keyChanged)
                await ResetOlderBluetoothListener();
            selectingSource = false;
            UpdateControls();
        }

        if (legacy == LegacyBluetoothAction.Listener)
            await RunCompanionConnection(false, legacyListener: true);
        else if (legacy == LegacyBluetoothAction.RestartOrRestore)
            await ConnectLegacyPhone();
        else
            await RefreshStatus();
    }
    private WifiProfile[] ReadSettingsProfiles()
    {
        try { return ReadWifiProfiles(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            lastMessage = Friendly(e);
            return [];
        }
    }

    private static WifiProfile[] ReadWifiProfiles()
    {
        using var wifi = new WifiNative();
        return wifi.Profiles();
    }

    private LegacyBluetoothAction ShowBluetoothTroubleshooting(IWin32Window owner, ref bool keyChanged)
    {
        using var dialog = new IPhoneLinkForm(true, phoneSettings != null, CompanionSettings.HasKey,
            DirectPhoneLink.IsSaved, File.Exists(PhoneBackend.RadioJournal),
            ConfigurePhone, DirectPhoneLink.VerifyAndSaveAsync) { Icon = Icon };
        dialog.ShowDialog(owner);
        keyChanged |= dialog.KeyChanged;
        return dialog.LegacyAction;
    }

    private async Task ConfigureIPhoneLink(bool fromSource = false, bool firstRun = false)
    {
        if (busy || closing || exitRequested || connectionCoordinator.IsRunning || (selectingSource && !fromSource))
            return;
        bool wasSelecting = selectingSource;
        selectingSource = true;
        UpdateControls();
        try
        {
            if (firstRun && !FirstRunSetup.ShouldOffer())
                return;
            var profile = ShowPhoneWizard(this, firstRun);
            if (profile != null)
                await ResetOlderBluetoothListener();
        }
        catch (Exception e) { lastMessage = CompanionStartupMessage(e); }
        finally
        {
            selectingSource = wasSelecting;
            UpdateControls();
        }
        if (!wasSelecting)
            await RefreshStatus();
    }

    private PhoneSettings? ShowPhoneWizard(IWin32Window owner, bool firstRun = false)
    {
        if (state != "idle" || File.Exists(RecoveryJournal.FilePath))
        {
            MessageBox.Show(owner, "Stop sharing and restore its settings before linking an iPhone.", "Link your iPhone");
            return null;
        }
        bool replacing = DirectPhoneLink.IsSaved;
        using var draft = new PhoneLinkDraft(replacing, DirectPhoneLink.VerifyNewIdentityAsync, (hotspot, key, identity) =>
        {
            if (state != "idle" || File.Exists(RecoveryJournal.FilePath))
                throw new InvalidOperationException("Stop sharing and restore its settings before saving the iPhone.");
            DirectPhoneLink.CommitNewSetup(hotspot, key, identity);
        });
        using var wizard = new PhoneSetupWizard(phoneSettings, replacing, CompanionSettings.HasKey,
            ReadWifiProfiles, CompanionSettings.LoadKey, draft) { Icon = Icon };
        if (firstRun)
            FirstRunSetup.MarkSeen();
        if (wizard.ShowDialog(owner) != DialogResult.OK)
            return null;
        phoneSettings = wizard.Result;
        lastMessage = "";
        companionStartupError = null;
        return phoneSettings;
    }

    private async Task ResetOlderBluetoothListener()
    {
        if (bleStarting is { IsCompleted: false })
        {
            try { await bleStarting; }
            catch { }
        }
        bleHost?.Dispose();
        bleHost = null;
        bleStarting = null;
    }
}
