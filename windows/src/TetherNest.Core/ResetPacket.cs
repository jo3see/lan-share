using System.Buffers.Binary;
using System.Security.Cryptography;

namespace TetherNest.Core;
public static class ResetPacket
{
    public static readonly Guid ServiceId = new("26797AD1-DD18-4B68-9781-D4413C00673E");
    public static readonly Guid CommandId = new("6A7959EC-D587-47BC-B086-C658851AC633");
    public static readonly Guid ReceiptId = new("DEC99BC9-140D-445A-A6BC-2FDCDAA6C4C5");
    private const byte CommandDomain = 1;
    private const byte ReceiptDomain = 2;

    public static (byte[] Command, byte[] Receipt) Create(byte[] key) =>
        Create(key, CommandDomain, ReceiptDomain);

    public static (byte[] Command, byte[] Receipt) CreateVerification(byte[] key) =>
        Create(key, 3, 4);

    private static (byte[] Command, byte[] Receipt) Create(byte[] key, byte commandDomain, byte receiptDomain)
    {
        if(key.Length!=16)throw new ArgumentException("Pairing code must contain 16 bytes.");
        var id = RandomNumberGenerator.GetBytes(8);
        BinaryPrimitives.WriteUInt32BigEndian(id, checked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        return (Make(commandDomain, id, key), Make(receiptDomain, id, key));
    }

    private static byte[] Make(byte domain, byte[] id, byte[] key)
    {
        var signed = new byte[9];
        signed[0] = domain;
        id.CopyTo(signed, 1);
        var mac = HMACSHA256.HashData(key, signed);
        var packet = new byte[20];
        id.CopyTo(packet, 0);
        mac.AsSpan(0, 12).CopyTo(packet.AsSpan(8));
        return packet;
    }
}
