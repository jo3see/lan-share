using System.Security.Cryptography;

namespace TetherNest.Core;

public static class DirectBleExchange
{
    public static async Task Exchange(byte[] key, bool verifyOnly,
        Func<byte[], CancellationToken, Task> write,
        Func<CancellationToken, Task<byte[]>> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var (command, expected) = verifyOnly ? ResetPacket.CreateVerification(key) : ResetPacket.Create(key);
        byte[]? actual = null;
        try
        {
            await write(command, token); // A write can schedule the reset even if the response times out.
            token.ThrowIfCancellationRequested();
            actual = await read(token);
            token.ThrowIfCancellationRequested();
            if (actual.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(actual, expected))
                throw new InvalidOperationException("The iPhone receipt did not authenticate. Verify the iPhone link in Windows settings.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(command);
            CryptographicOperations.ZeroMemory(expected);
            if (actual != null)
                CryptographicOperations.ZeroMemory(actual);
        }
    }
}
