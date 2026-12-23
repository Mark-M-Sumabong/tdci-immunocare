using ImmunoCare.Domain.Auditing;

namespace ImmunoCare.UnitTests.Auditing;

/// <summary>The journal's hash chain and its verifier (medical-request-audit-communication.md, A4).</summary>
public sealed class EventChainTests
{
    private static List<MedicalRequestEvent> Chain(int length)
    {
        var rows = new List<MedicalRequestEvent>();
        for (var i = 0; i < length; i++)
        {
            var row = new MedicalRequestEvent
            {
                ClientId = 1,
                MedicalRequestId = 1949,
                OccurredAt = new DateTimeOffset(2026, 12, 9, 3, 14, 0, TimeSpan.Zero).AddMinutes(i).AddTicks(7),
                ActionCode = "request.edited",
                Category = RequestEventCategory.Request,
                Sensitivity = EventSensitivity.Standard,
                Parameters = $$"""{"fields":["priority"],"n":{{i}}}""",
                SearchText = "request details updated",
                ActorUserId = 5,
                ActorRoles = "Crewing Officer",
                Channel = EventChannel.WebPortal,
                PrevHash = [],
                Hash = [],
            };
            var previous = rows.LastOrDefault();
            EventChain.Link(row, previous?.ChainSeq ?? 0, previous?.Hash);
            rows.Add(row);
        }

        return rows;
    }

    private static (ChainFailure? Failure, ChainVerifier Verifier) Verify(IEnumerable<MedicalRequestEvent> rows, long anchorSeq = 0, byte[]? anchorHash = null)
    {
        var verifier = new ChainVerifier(anchorSeq, anchorHash);
        foreach (var row in rows)
        {
            if (!verifier.Feed(row))
            {
                break;
            }
        }

        return (verifier.Finish(), verifier);
    }

    [Fact]
    public void AnUntouchedChain_Verifies()
    {
        var rows = Chain(5);
        var (failure, verifier) = Verify(rows);

        Assert.Null(failure);
        Assert.Equal(5, verifier.RecordsChecked);
        Assert.Equal(5, verifier.HeadSeq);
        Assert.Equal(rows[^1].Hash, verifier.HeadHash);
        Assert.Equal(EventChain.Genesis, rows[0].PrevHash);
        Assert.Equal([1L, 2, 3, 4, 5], rows.Select(r => r.ChainSeq));
    }

    [Fact]
    public void AnEmptyChain_Verifies()
    {
        var (failure, verifier) = Verify([]);
        Assert.Null(failure);
        Assert.Equal(0, verifier.HeadSeq);
        Assert.Null(verifier.HeadHash);
    }

    [Fact]
    public void AChangedRecord_IsFound()
    {
        var rows = Chain(5);
        rows[2].ActorUserId = 6;

        Assert.Equal(new ChainFailure(3, IntegrityFailureKind.Changed), Verify(rows).Failure);
    }

    [Fact]
    public void AChangedParameter_IsFound()
    {
        var rows = Chain(5);
        rows[1].Parameters = """{"fields":["remarks"],"n":1}""";

        Assert.Equal(new ChainFailure(2, IntegrityFailureKind.Changed), Verify(rows).Failure);
    }

    [Fact]
    public void ADeletedRecord_IsFound()
    {
        var rows = Chain(5);
        rows.RemoveAt(2);

        Assert.Equal(new ChainFailure(3, IntegrityFailureKind.Missing), Verify(rows).Failure);
    }

    [Fact]
    public void ReorderedRecords_AreFound_EvenWithTheirOwnHashesRecomputed()
    {
        var rows = Chain(5);
        (rows[1].ChainSeq, rows[2].ChainSeq) = (rows[2].ChainSeq, rows[1].ChainSeq);
        rows[1].Hash = EventChain.HashOf(rows[1]);
        rows[2].Hash = EventChain.HashOf(rows[2]);
        var reordered = rows.OrderBy(r => r.ChainSeq).ToList();

        Assert.Equal(new ChainFailure(2, IntegrityFailureKind.OutOfOrder), Verify(reordered).Failure);
    }

    [Fact]
    public void ReorderedRecords_WithoutRecomputing_AreFound()
    {
        var rows = Chain(5);
        (rows[1].ChainSeq, rows[2].ChainSeq) = (rows[2].ChainSeq, rows[1].ChainSeq);

        Assert.NotNull(Verify(rows.OrderBy(r => r.ChainSeq)).Failure);
    }

    [Fact]
    public void RowsDeletedFromTheEnd_AreFound_AgainstTheLastCheck()
    {
        var rows = Chain(5);
        var anchor = rows[^1];
        rows.RemoveRange(3, 2);

        Assert.Null(Verify(rows).Failure);
        Assert.Equal(new ChainFailure(4, IntegrityFailureKind.Missing), Verify(rows, anchor.ChainSeq, anchor.Hash).Failure);
    }

    [Fact]
    public void AChainRebuiltFromScratch_IsFound_AgainstTheLastCheck()
    {
        var rows = Chain(5);
        var (anchorSeq, anchorHash) = (rows[3].ChainSeq, rows[3].Hash.ToArray());
        rows[1].ActorUserId = 6;
        for (var i = 1; i < rows.Count; i++)
        {
            EventChain.Link(rows[i], rows[i - 1].ChainSeq, rows[i - 1].Hash);
        }

        Assert.Null(Verify(rows).Failure);
        Assert.Equal(new ChainFailure(4, IntegrityFailureKind.Changed), Verify(rows, anchorSeq, anchorHash).Failure);
    }

    [Fact]
    public void TheHash_SurvivesTheDatabasesRoundTrip()
    {
        var row = Chain(1)[0];
        var stored = row.Hash;

        // jsonb reorders keys and drops spaces; timestamptz keeps microseconds (Link already stored that precision).
        row.Parameters = """{ "n" : 0, "fields" : [ "priority" ] }""";
        row.OccurredAt = row.OccurredAt.ToOffset(TimeSpan.FromHours(8));

        Assert.Equal(stored, EventChain.HashOf(row));
        Assert.Equal(0, row.OccurredAt.UtcTicks % 10);
    }
}
