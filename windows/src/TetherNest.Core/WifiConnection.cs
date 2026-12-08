namespace TetherNest.Core;

// Uses the same join/verification contract, but never cycles Bluetooth for ordinary Wi-Fi.
public static class WifiConnection
{
    public static async Task Connect(IPhoneConnectionBackend backend,string target,Action<string> report,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var original=backend.CurrentProfile();
        if(original==target && await backend.VerifyInternet(token)) return;
        bool joining=false;
        try {
            token.ThrowIfCancellationRequested();
            if(backend.CurrentProfile()!=original)throw new InvalidOperationException("Wi-Fi changed outside TetherNest. Your selection was left alone.");
            report("Joining Wi-Fi · "+target);joining=true;
            await backend.Join(target,token);
            report("Checking internet through Wi-Fi");
            if(!await backend.VerifyInternet(token))throw new InvalidOperationException("Wi-Fi connected, but internet could not be verified. Check for a network sign-in page.");
        }catch(Exception failure){
            var current=backend.CurrentProfile();
            if(joining&&original!=null&&original!=target&&(current==null||current==target)) {
                report("Restoring previous Wi-Fi");
                try{await backend.Join(original,CancellationToken.None);}
                catch(Exception restore){throw new InvalidOperationException(failure.Message+" Previous Wi-Fi could not be restored: "+restore.Message,failure);}
            }
            throw;
        }
    }
}
