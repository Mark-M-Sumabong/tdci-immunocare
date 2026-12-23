using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ImmunoCare.Domain.Auditing;

/// <summary>
/// The journal's hash chain (medical-request-audit-communication.md, A4): each row's hash covers its own content and the
/// previous row's hash, per client, in <see cref="MedicalRequestEvent.ChainSeq"/> order.
/// </summary>
/// <remarks>
/// The content is hashed in a fixed, length-prefixed form, so no two different rows give the same bytes. Values are taken
/// as the database gives them back: times to the microsecond (PostgreSQL's precision) and the parameters as canonical
/// JSON (keys sorted, no spaces), since <c>jsonb</c> doesn't keep the written order.
/// </remarks>
public static class EventChain
{
    public const int HashLength = 32;

    /// <summary>The previous hash of a client's first row.</summary>
    public static byte[] Genesis => new byte[HashLength];

    /// <summary>The time as PostgreSQL stores it: UTC, to the microsecond. Writers store this value so the hash still matches.</summary>
    public static DateTimeOffset ToStoredPrecision(DateTimeOffset value)
    {
        var utcTicks = value.UtcTicks;
        return new DateTimeOffset(utcTicks - (utcTicks % 10), TimeSpan.Zero);
    }

    /// <summary>SHA-256 of the row's content followed by <see cref="MedicalRequestEvent.PrevHash"/>.</summary>
    public static byte[] HashOf(MedicalRequestEvent row)
    {
        ArgumentNullException.ThrowIfNull(row);
        using var buffer = new MemoryStream();
        WriteLong(buffer, row.ClientId);
        WriteLong(buffer, row.MedicalRequestId);
        WriteLong(buffer, row.ChainSeq);
        WriteLong(buffer, ToStoredPrecision(row.OccurredAt).UtcTicks / 10);
        WriteText(buffer, row.ActionCode);
        WriteText(buffer, row.Category.ToString());
        WriteText(buffer, row.Sensitivity.ToString());
        WriteText(buffer, CanonicalJson(row.Parameters));
        WriteText(buffer, row.SearchText);
        WriteOptionalLong(buffer, row.ActorUserId);
        WriteText(buffer, row.ActorRoles);
        WriteText(buffer, row.Channel.ToString());
        WriteText(buffer, row.OnBehalfOfKind?.ToString());
        WriteOptionalLong(buffer, row.OnBehalfOfId);
        WriteText(buffer, row.Source?.ToString());
        buffer.WriteByte(row.Backfilled ? (byte)1 : (byte)0);
        WriteText(buffer, row.SourceKey);
        buffer.Write(row.PrevHash);
        return SHA256.HashData(buffer.ToArray());
    }

    /// <summary>Links a new row after <paramref name="previous"/> (null for the client's first row) and sets its hash.</summary>
    public static void Link(MedicalRequestEvent row, long previousSeq, byte[]? previousHash)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.OccurredAt = ToStoredPrecision(row.OccurredAt);
        row.ChainSeq = previousSeq + 1;
        row.PrevHash = previousHash ?? Genesis;
        row.Hash = HashOf(row);
    }

    /// <summary>The same JSON with object keys sorted and no whitespace; numbers and strings kept as written.</summary>
    public static string CanonicalJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            WriteCanonical(writer, document.RootElement);
        }

        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static void WriteLong(Stream buffer, long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        buffer.Write(bytes);
    }

    private static void WriteOptionalLong(Stream buffer, long? value)
    {
        buffer.WriteByte(value is null ? (byte)0 : (byte)1);
        WriteLong(buffer, value ?? 0);
    }

    private static void WriteText(Stream buffer, string? value)
    {
        if (value is null)
        {
            WriteLong(buffer, -1);
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(value);
        WriteLong(buffer, bytes.Length);
        buffer.Write(bytes);
    }
}

/// <summary>The first problem a chain walk found.</summary>
public sealed record ChainFailure(long Seq, IntegrityFailureKind Kind);

/// <summary>
/// Walks one client's chain in <see cref="MedicalRequestEvent.ChainSeq"/> order, a batch at a time (A4). Feed every row
/// from the first, then call <see cref="Finish"/>; it stops at the first failure.
/// </summary>
/// <remarks>
/// The anchor is the head of the last passing check. Walking alone can't see rows deleted from the end of the chain, or
/// a chain recomputed from scratch; comparing with the anchor can, as far as the anchor itself is trusted (its hash is
/// also written to the application log, outside the database).
/// </remarks>
public sealed class ChainVerifier(long anchorSeq = 0, byte[]? anchorHash = null)
{
    private long expectedSeq = 1;
    private byte[] previousHash = EventChain.Genesis;

    public long RecordsChecked { get; private set; }

    public ChainFailure? Failure { get; private set; }

    /// <summary>The last row that passed; 0 and null before the first.</summary>
    public long HeadSeq => expectedSeq - 1;

    public byte[]? HeadHash => HeadSeq == 0 ? null : previousHash;

    /// <summary>Checks the next row; false once a failure is found (later rows are ignored).</summary>
    public bool Feed(MedicalRequestEvent row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (Failure is not null)
        {
            return false;
        }

        if (row.ChainSeq != expectedSeq)
        {
            // A higher number means rows before it are gone; a lower or repeated one means the order was changed.
            Failure = new ChainFailure(expectedSeq, row.ChainSeq > expectedSeq ? IntegrityFailureKind.Missing : IntegrityFailureKind.OutOfOrder);
            return false;
        }

        if (!row.PrevHash.AsSpan().SequenceEqual(previousHash))
        {
            Failure = new ChainFailure(row.ChainSeq, IntegrityFailureKind.OutOfOrder);
            return false;
        }

        if (!EventChain.HashOf(row).AsSpan().SequenceEqual(row.Hash))
        {
            Failure = new ChainFailure(row.ChainSeq, IntegrityFailureKind.Changed);
            return false;
        }

        if (row.ChainSeq == anchorSeq && anchorHash is not null && !row.Hash.AsSpan().SequenceEqual(anchorHash))
        {
            // The row is consistent with its neighbours, but not with the last check: the chain was rebuilt.
            Failure = new ChainFailure(row.ChainSeq, IntegrityFailureKind.Changed);
            return false;
        }

        previousHash = row.Hash;
        expectedSeq++;
        RecordsChecked++;
        return true;
    }

    /// <summary>Ends the walk: a chain shorter than the last passing check lost its last rows.</summary>
    public ChainFailure? Finish()
    {
        if (Failure is null && HeadSeq < anchorSeq)
        {
            Failure = new ChainFailure(HeadSeq + 1, IntegrityFailureKind.Missing);
        }

        return Failure;
    }
}
