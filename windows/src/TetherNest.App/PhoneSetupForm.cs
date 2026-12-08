using System.Diagnostics;
namespace TetherNest;
public sealed class PhoneSetupForm:Form
{
    public PhoneSettings? SelectedSettings {get;private set;}
    public PhoneSetupForm(WifiProfile[] profiles,PhoneSettings? prior, bool legacyBluetooth = false, bool saveSelection = true, Action<PhoneSettings>? onSelected = null)
    {
        AutoScaleDimensions=new SizeF(96,96); AutoScaleMode=AutoScaleMode.Dpi; Font=new Font("Segoe UI",10);
        Text="TetherNest · iPhone setup";ClientSize=new(470,600);StartPosition=FormStartPosition.CenterParent;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;
        var layout=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(18),AutoScroll=true};Controls.Add(layout);
        layout.Controls.Add(new Label{AutoSize=true,MaximumSize=new(425,0),Text="1. Scan the QR code to add the TetherNest shortcut.\n2. In Shortcuts, turn Enabled on for the Bluetooth trigger. Leave Confirm Before Run off."});
        using var qrStream = typeof(PhoneSetupForm).Assembly.GetManifestResourceStream("TetherNest.SetupQr.png")
            ?? throw new InvalidOperationException("The iPhone setup QR code is missing.");
        using var original = Image.FromStream(qrStream);
        var qr = new PictureBox { Image = new Bitmap(original), Size = new Size(212,212),
            SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White, Margin = new Padding(0,12,0,8),
            AccessibleName = "Scan to add the TetherNest iPhone shortcut" };
        Disposed += (_,_) => qr.Image?.Dispose();
        layout.Controls.Add(qr);
        var link=new LinkLabel{Text="View Shortcuts setup link",AutoSize=true,Margin=new Padding(0,12,0,12)};
        link.LinkClicked+=(_,_)=>Process.Start(new ProcessStartInfo("https://www.icloud.com/shortcuts/d9444411a7cc4d6abbeb01ad9bff7124"){UseShellExecute=true});layout.Controls.Add(link);
        layout.Controls.Add(new Label{Text="Saved iPhone hotspot (pair and join it once in Windows first)",AutoSize=true});
        var picker=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=425};picker.Items.AddRange(profiles.Cast<object>().ToArray());
        picker.SelectedItem=profiles.FirstOrDefault(p=>p.InterfaceId==prior?.InterfaceId&&p.Name==prior.Profile);layout.Controls.Add(picker);
        var consent=new CheckBox{Text="Shortcut enabled; allow Bluetooth to restart when I connect",AutoSize=true,MaximumSize=new(425,0),Margin=new Padding(0,16,0,8),Checked=prior!=null};if (legacyBluetooth) layout.Controls.Add(consent);
        if (legacyBluetooth)
            layout.Controls.Add(new Label{Text="This briefly disconnects all Bluetooth devices. Nothing connects automatically when TetherNest opens.",AutoSize=true,MaximumSize=new(425,0)});
        var footer=new Panel {Dock=DockStyle.Bottom,Height=52,Padding=new Padding(18,8,18,8)}; Controls.Add(footer);
        var save=new Button{Text="Save setup",Dock=DockStyle.Right,Width=120};
        save.Click+=(_,_)=>{if(picker.SelectedItem is not WifiProfile p || legacyBluetooth && !consent.Checked){MessageBox.Show(this,legacyBluetooth ? "Choose the hotspot and confirm its setup first." : "Choose the saved iPhone hotspot first.");return;}SelectedSettings=new(p.InterfaceId,p.Name);if (onSelected != null) onSelected(SelectedSettings); else { if (saveSelection) SelectedSettings.Save(); DialogResult=DialogResult.OK; }};footer.Controls.Add(save);
    }
}
