using System.Security.Cryptography;

namespace TetherNest;

internal sealed class PhoneSetupWizard : Form
{
    private readonly PhoneSettings? current;
    private readonly bool replacing;
    private readonly bool useSavedKey;
    private readonly Func<WifiProfile[]> profiles;
    private readonly Func<byte[]> loadKey;
    private readonly PhoneLinkDraft draft;
    private readonly Panel page = new() { Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel footer = new() { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill };
    private readonly Button next = new() { Text = "Continue", AutoSize = true };
    private readonly Button back = new() { Text = "Back", AutoSize = true };
    private readonly Label heading = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 15) };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(545, 0) };
    private CancellationTokenSource? running;
    private TextBox? code;
    private int step;
    internal PhoneSettings? Result { get; private set; }

    internal PhoneSetupWizard(PhoneSettings? current, bool replacing, bool useSavedKey, Func<WifiProfile[]> profiles,
        Func<byte[]> loadKey, PhoneLinkDraft draft)
    {
        this.current = current;
        this.replacing = replacing;
        this.useSavedKey = useSavedKey && !replacing;
        this.profiles = profiles;
        this.loadKey = loadKey;
        this.draft = draft;
        step = replacing ? 0 : 1;
        SettingsNavigation.StyleDialog(this, replacing ? "Link new iPhone" : "Link your iPhone", new Size(580, 610));
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(16), ColumnCount = 1, RowCount = 4 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(layout);
        layout.Controls.Add(heading);
        layout.Controls.Add(page);
        layout.Controls.Add(status);
        layout.Controls.Add(footer);
        footer.AutoSize = true;
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        footer.Controls.AddRange([next, cancel, back]);
        CancelButton = cancel;
        next.Click += async (_, _) => await Advance();
        back.Click += (_, _) => { step--; ShowPage(); };
        FormClosing += (_, _) => running?.Cancel();
        ShowPage();
    }

    private void ShowPage()
    {
        foreach (Control control in page.Controls.Cast<Control>().ToArray())
            control.Dispose();
        code = null;
        status.Text = "";
        back.Visible = step > 1;
        next.Enabled = true;
        next.Text = step switch { 0 => "Replace iPhone setup", 2 => "Verify and continue", 3 => "Refresh saved Wi-Fi", _ => "Continue" };
        heading.Text = step switch
        {
            0 => "Replace the current iPhone setup?",
            1 => "1. Install TetherNest Companion",
            2 => "2. Link over Bluetooth",
            _ => "3. Set up the Shortcut and hotspot"
        };
        if (step == 3)
        {
            try
            {
                var setup = new PhoneSetupForm(profiles(), replacing ? null : current, saveSelection: false, onSelected: Finish)
                {
                    TopLevel = false,
                    FormBorderStyle = FormBorderStyle.None,
                    Dock = DockStyle.Fill,
                    Margin = Padding.Empty,
                    BackColor = SystemColors.Control,
                    ForeColor = SystemColors.ControlText,
                    ShowInTaskbar = false
                };
                page.Controls.Add(setup);
                setup.Show();
            }
            catch (Exception e) { status.Text = $"Could not read saved Windows Wi-Fi profiles. {e.Message}"; }
            return;
        }

        var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, Padding = new Padding(0, 12, 0, 0) };
        page.Controls.Add(body);
        void Explain(string text) => body.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(530, 0),
            Margin = new Padding(0, 0, 0, 12) });
        switch (step)
        {
            case 0:
                Explain(current == null ? "Current setup: saved iPhone link." : $"Current saved hotspot: {current.Profile}");
                Explain("TetherNest switches to the new setup after the phone verifies and you save its hotspot.");
                break;
            case 1:
                Explain("Companion install QR");
                Explain("The App Store listing is pending. Continue if Companion is already installed on the iPhone.");
                break;
            case 2:
                Explain("Pair the iPhone with Windows over Bluetooth and open TetherNest Companion for setup.");
                if (useSavedKey)
                    Explain("TetherNest will use the saved Companion pairing code.");
                else
                {
                    Explain("Enter the 32-character Companion pairing code.");
                    code = new TextBox { Width = 420, MaxLength = 64, UseSystemPasswordChar = true,
                        AccessibleName = "Companion pairing code" };
                    body.Controls.Add(code);
                }
                break;
        }
    }

    private async Task Advance()
    {
        if (step == 0)
        {
            draft.ConfirmReplacement();
            step = 1;
            ShowPage();
            return;
        }
        if (step == 1)
        {
            step = 2;
            ShowPage();
            return;
        }
        if (step == 3)
        {
            ShowPage();
            return;
        }

        byte[]? key = null;
        using var cancellation = new CancellationTokenSource();
        running = cancellation;
        next.Enabled = back.Enabled = false;
        if (code != null)
            code.Enabled = false;
        try
        {
            key = useSavedKey ? loadKey() : CompanionSettings.ParsePairingCode(code?.Text ?? "");
            await draft.VerifyAsync(key, message => { if (!IsDisposed) status.Text = message; }, cancellation.Token);
            if (IsDisposed || cancellation.IsCancellationRequested)
                return;
            code?.Clear();
            step = 3;
            ShowPage();
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed && !cancellation.IsCancellationRequested)
                status.Text = "iPhone verification timed out.";
        }
        catch (Exception e)
        {
            if (!IsDisposed)
                status.Text = e is InvalidOperationException ? e.Message : "Could not verify the iPhone link.";
        }
        finally
        {
            if (key != null)
                CryptographicOperations.ZeroMemory(key);
            running = null;
            if (!IsDisposed)
            {
                next.Enabled = back.Enabled = true;
                if (code != null)
                    code.Enabled = true;
            }
        }
    }

    private void Finish(PhoneSettings hotspot)
    {
        try
        {
            draft.Complete(hotspot);
            Result = hotspot;
            DialogResult = DialogResult.OK;
        }
        catch (Exception e)
        {
            status.Text = e is InvalidOperationException ? e.Message : "Could not save the verified iPhone setup.";
        }
    }
}