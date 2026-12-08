namespace TetherNest;
internal static class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className,string title);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr window,int command);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--broker" && int.TryParse(args[2], out int parent))
        {
            try { Broker.Run(args[1], parent); } catch { /* No UI in privileged mode; connection failure surfaces in the widget. */ }
            return;
        }
        using var instance = new Mutex(true, @"Local\TetherNest.Desktop", out bool first);
        if(!first) {
            var window = FindWindow(null,"TetherNest");
            if(window != IntPtr.Zero) { ShowWindowAsync(window,9); SetForegroundWindow(window); }
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
