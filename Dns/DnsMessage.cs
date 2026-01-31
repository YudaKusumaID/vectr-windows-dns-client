using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Vectr.Dns;

/// <summary>
/// DNS message encoding/decoding per RFC 1035.
/// Supports basic A, AAAA, and CNAME record types.
/// </summary>
public class DnsMessage
{
    /// <summary>
    /// Transaction ID for matching queries to responses.
    /// </summary>
    public ushort Id { get; set; }

    /// <summary>
    /// DNS header flags.
    /// </summary>
    public DnsFlags Flags { get; set; } = new();

    /// <summary>
    /// Questions in this message.
    /// </summary>
    public List<DnsQuestion> Questions { get; set; } = new();

    /// <summary>
    /// Answer resource records.
    /// </summary>
    public List<DnsResourceRecord> Answers { get; set; } = new();

    /// <summary>
    /// Authority resource records.
    /// </summary>
    public List<DnsResourceRecord> Authority { get; set; } = new();

    /// <summary>
    /// Additional resource records.
    /// </summary>
    public List<DnsResourceRecord> Additional { get; set; } = new();

    /// <summary>
    /// Raw bytes of the message (for forwarding).
    /// </summary>
    public byte[]? RawBytes { get; set; }

    /// <summary>
    /// Parse a DNS message from bytes.
    /// </summary>
    public static DnsMessage Parse(byte[] data)
    {
        var message = new DnsMessage { RawBytes = data };
        var span = data.AsSpan();
        int offset = 0;

        // Header (12 bytes)
        message.Id = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));
        offset += 2;

        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));
        message.Flags = DnsFlags.FromUInt16(flags);
        offset += 2;

        ushort qdCount = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));
        offset += 2;
        ushort anCount = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));
        offset += 2;
        ushort nsCount = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));
        offset += 2;
        ushort arCount = BinaryPrimitives.ReadUInt16BigEndian(span.Slice(offset, 2));
        offset += 2;

        // Questions
        for (int i = 0; i < qdCount; i++)
        {
            var question = ParseQuestion(span, ref offset);
            message.Questions.Add(question);
        }

        // Answers
        for (int i = 0; i < anCount; i++)
        {
            var rr = ParseResourceRecord(span, ref offset);
            message.Answers.Add(rr);
        }

        // Authority
        for (int i = 0; i < nsCount; i++)
        {
            var rr = ParseResourceRecord(span, ref offset);
            message.Authority.Add(rr);
        }

        // Additional
        for (int i = 0; i < arCount; i++)
        {
            var rr = ParseResourceRecord(span, ref offset);
            message.Additional.Add(rr);
        }

        return message;
    }

    /// <summary>
    /// Encode this message to bytes.
    /// </summary>
    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        using var writer = new BinaryWriter(ms);

        // Header
        WriteUInt16BE(writer, Id);
        WriteUInt16BE(writer, Flags.ToUInt16());
        WriteUInt16BE(writer, (ushort)Questions.Count);
        WriteUInt16BE(writer, (ushort)Answers.Count);
        WriteUInt16BE(writer, (ushort)Authority.Count);
        WriteUInt16BE(writer, (ushort)Additional.Count);

        // Questions
        foreach (var q in Questions)
        {
            WriteName(writer, q.Name);
            WriteUInt16BE(writer, (ushort)q.Type);
            WriteUInt16BE(writer, (ushort)q.Class);
        }

        // Resource Records (Answers, Authority, Additional)
        foreach (var rr in Answers.Concat(Authority).Concat(Additional))
        {
            WriteName(writer, rr.Name);
            WriteUInt16BE(writer, (ushort)rr.Type);
            WriteUInt16BE(writer, (ushort)rr.Class);
            WriteUInt32BE(writer, rr.Ttl);
            WriteUInt16BE(writer, (ushort)rr.RData.Length);
            writer.Write(rr.RData);
        }

        return ms.ToArray();
    }

    /// <summary>
    /// Create a simple A record query.
    /// </summary>
    public static DnsMessage CreateQuery(string domain, DnsRecordType type = DnsRecordType.A)
    {
        return new DnsMessage
        {
            Id = (ushort)Random.Shared.Next(0, 65536),
            Flags = new DnsFlags { RecursionDesired = true },
            Questions = new List<DnsQuestion>
            {
                new() { Name = domain, Type = type, Class = DnsClass.IN }
            }
        };
    }

    private static DnsQuestion ParseQuestion(ReadOnlySpan<byte> data, ref int offset)
    {
        var name = ParseName(data, ref offset);
        var type = (DnsRecordType)BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
        offset += 2;
        var cls = (DnsClass)BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
        offset += 2;

        return new DnsQuestion { Name = name, Type = type, Class = cls };
    }

    private static DnsResourceRecord ParseResourceRecord(ReadOnlySpan<byte> data, ref int offset)
    {
        var name = ParseName(data, ref offset);
        var type = (DnsRecordType)BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
        offset += 2;
        var cls = (DnsClass)BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
        offset += 2;
        var ttl = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
        offset += 4;
        var rdLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
        offset += 2;
        var rdata = data.Slice(offset, rdLength).ToArray();
        offset += rdLength;

        return new DnsResourceRecord
        {
            Name = name,
            Type = type,
            Class = cls,
            Ttl = ttl,
            RData = rdata
        };
    }

    private static string ParseName(ReadOnlySpan<byte> data, ref int offset)
    {
        var sb = new StringBuilder();
        bool jumped = false;
        int savedOffset = 0;

        while (true)
        {
            byte length = data[offset];

            // Compression pointer
            if ((length & 0xC0) == 0xC0)
            {
                if (!jumped)
                {
                    savedOffset = offset + 2;
                }
                int pointer = ((length & 0x3F) << 8) | data[offset + 1];
                offset = pointer;
                jumped = true;
                continue;
            }

            offset++;

            if (length == 0)
                break;

            if (sb.Length > 0)
                sb.Append('.');

            sb.Append(Encoding.ASCII.GetString(data.Slice(offset, length)));
            offset += length;
        }

        if (jumped)
            offset = savedOffset;

        return sb.ToString();
    }

    private static void WriteName(BinaryWriter writer, string name)
    {
        foreach (var label in name.Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            writer.Write((byte)bytes.Length);
            writer.Write(bytes);
        }
        writer.Write((byte)0);
    }

    private static void WriteUInt16BE(BinaryWriter writer, ushort value)
    {
        Span<byte> buffer = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buffer, value);
        writer.Write(buffer);
    }

    private static void WriteUInt32BE(BinaryWriter writer, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        writer.Write(buffer);
    }
}

/// <summary>
/// DNS header flags.
/// </summary>
public class DnsFlags
{
    public bool IsResponse { get; set; }
    public byte Opcode { get; set; }
    public bool AuthoritativeAnswer { get; set; }
    public bool Truncation { get; set; }
    public bool RecursionDesired { get; set; }
    public bool RecursionAvailable { get; set; }
    public byte ResponseCode { get; set; }

    public ushort ToUInt16()
    {
        ushort flags = 0;
        if (IsResponse) flags |= 0x8000;
        flags |= (ushort)((Opcode & 0x0F) << 11);
        if (AuthoritativeAnswer) flags |= 0x0400;
        if (Truncation) flags |= 0x0200;
        if (RecursionDesired) flags |= 0x0100;
        if (RecursionAvailable) flags |= 0x0080;
        flags |= (ushort)(ResponseCode & 0x0F);
        return flags;
    }

    public static DnsFlags FromUInt16(ushort value)
    {
        return new DnsFlags
        {
            IsResponse = (value & 0x8000) != 0,
            Opcode = (byte)((value >> 11) & 0x0F),
            AuthoritativeAnswer = (value & 0x0400) != 0,
            Truncation = (value & 0x0200) != 0,
            RecursionDesired = (value & 0x0100) != 0,
            RecursionAvailable = (value & 0x0080) != 0,
            ResponseCode = (byte)(value & 0x0F)
        };
    }
}

/// <summary>
/// DNS question section entry.
/// </summary>
public class DnsQuestion
{
    public string Name { get; set; } = "";
    public DnsRecordType Type { get; set; }
    public DnsClass Class { get; set; }
}

/// <summary>
/// DNS resource record.
/// </summary>
public class DnsResourceRecord
{
    public string Name { get; set; } = "";
    public DnsRecordType Type { get; set; }
    public DnsClass Class { get; set; }
    public uint Ttl { get; set; }
    public byte[] RData { get; set; } = Array.Empty<byte>();

    /// <summary>
    /// Get the IP address from A or AAAA record.
    /// </summary>
    public string? GetIpAddress()
    {
        if (Type == DnsRecordType.A && RData.Length == 4)
        {
            return $"{RData[0]}.{RData[1]}.{RData[2]}.{RData[3]}";
        }
        if (Type == DnsRecordType.AAAA && RData.Length == 16)
        {
            return new System.Net.IPAddress(RData).ToString();
        }
        return null;
    }
}

/// <summary>
/// Common DNS record types.
/// </summary>
public enum DnsRecordType : ushort
{
    A = 1,
    NS = 2,
    CNAME = 5,
    SOA = 6,
    PTR = 12,
    MX = 15,
    TXT = 16,
    AAAA = 28,
    SRV = 33,
    ANY = 255
}

/// <summary>
/// DNS class values.
/// </summary>
public enum DnsClass : ushort
{
    IN = 1,    // Internet
    CS = 2,    // CSNET (obsolete)
    CH = 3,    // CHAOS
    HS = 4     // Hesiod
}
