using System.Security.Cryptography;
namespace TetherNest.Core;

public sealed class PendingReset
{
    public byte[] Command {get;}
    internal byte[] Expected {get;}
    internal TaskCompletionSource Completion {get;} = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Receipt => Completion.Task;
    internal PendingReset(byte[] command,byte[] expected){Command=command;Expected=expected;}
}
public sealed class ResetExchange
{
    private readonly object gate=new();
    private PendingReset? current;
    public PendingReset Begin(byte[] key) {
        lock(gate){if(current!=null)throw new InvalidOperationException("A reset request is already active.");
            var packet=ResetPacket.Create(key);return current=new(packet.Command,packet.Receipt);}
    }
    public bool Accept(ReadOnlySpan<byte> receipt) {
        lock(gate){if(current==null||!CryptographicOperations.FixedTimeEquals(receipt,current.Expected))return false;
            current.Completion.TrySetResult();return true;}
    }
    public void End(PendingReset request) {
        lock(gate){if(!ReferenceEquals(current,request))return;current=null;request.Completion.TrySetCanceled();CryptographicOperations.ZeroMemory(request.Expected);}
    }
}
