using Sermofur.Application;
using Sermofur.Domain;
using Sermofur.Infrastructure;
using Xunit.Abstractions;

namespace Sermofur.Tests;

public class MemoryTests(ITestOutputHelper report)
{
    private int busyRetries;

    [Fact]
    public void PersistsClaimsEvidenceRetexAndHistoryAcrossConnections()
    {
        using TestInstance fixture = new TestInstance();
        Guid id;
        using (SqliteStore store = fixture.Open())
        {
            MemoryService memory = fixture.Memory(store);
            MemoryRecord claim = memory.CreateClaim(TestInstance.Fact(), TestInstance.User, "once");
            id = claim.Id;
            MemoryRecord repeated = memory.CreateClaim(
                TestInstance.Fact(),
                TestInstance.User,
                "once"
            );
            Assert.Equal(id, repeated.Id);
            Assert.Equal(
                "idempotency_conflict",
                Assert
                    .Throws<SermofurException>(() =>
                        memory.CreateClaim(
                            TestInstance.Fact("different"),
                            TestInstance.User,
                            "once"
                        )
                    )
                    .Code
            );
            memory.CreateEvidence(
                new(id, EvidenceKind.SourceCode, "reference://code", "code-root"),
                TestInstance.User,
                null
            );
            memory.CreateRetex(
                new("test failed", "hypothesis refuted", "test before generalizing"),
                TestInstance.User,
                null
            );
            Assert.Equal(ConfidenceLevel.High, memory.Explain(id).Confidence.Level);
            memory.Invalidate(id, "new observation", "reviewer");
        }
        using SqliteStore reopened = fixture.Open(readOnly: true);
        ClaimExplanation explanation = fixture.Memory(reopened).Explain(id);
        Assert.Equal(KnowledgeStatus.Invalidated, explanation.Claim.Status);
        Assert.Equal(ConfidenceLevel.Low, explanation.Confidence.Level);
        Assert.Equal(2, explanation.History.Count);
        Assert.Equal(
            KnowledgeStatus.Proposed,
            RecordJson.Read<MemoryRecord>(explanation.History[1].PreviousState!).Status
        );
        Assert.Single(fixture.Memory(reopened).List(RecordKind.Retex));
    }

    [Fact]
    public void CrossClientIdsEvidenceHistoryCountsAndExportsAreIsolated()
    {
        using TestInstance fixture = new TestInstance();
        using SqliteStore store = fixture.Open();
        string a = fixture.Client(store, "client-a");
        string b = fixture.Client(store, "client-b");
        MemoryService memoryA = fixture.Memory(store, a);
        MemoryService memoryB = fixture.Memory(store, b);
        MemoryRecord claim = memoryA.CreateClaim(
            TestInstance.Fact("confidential-a"),
            TestInstance.User,
            null
        );
        MemoryRecord evidence = memoryA.CreateEvidence(
            new(claim.Id, EvidenceKind.SourceCode, "private-a", "lineage-a"),
            TestInstance.User,
            null
        );
        Assert.Empty(memoryB.List());
        Assert.Empty(fixture.Memory(store).List());
        Assert.Equal(
            "not_found",
            Assert.Throws<SermofurException>(() => memoryB.Get(claim.Id)).Code
        );
        Assert.Equal(
            "not_found",
            Assert.Throws<SermofurException>(() => memoryB.Get(evidence.Id)).Code
        );
        Assert.Equal(
            "not_found",
            Assert
                .Throws<SermofurException>(() =>
                    memoryB.CreateEvidence(
                        new(claim.Id, EvidenceKind.SourceCode, "copy", "root"),
                        TestInstance.User,
                        null
                    )
                )
                .Code
        );
        Assert.Empty(memoryB.Export());
        Assert.Empty(store.ReadHistory(claim.Id, new HashSet<string> { "client-b", "workspace" }));
    }

    [Fact]
    public void ChildCanReadParentButCannotMutateOrAttachProof()
    {
        using TestInstance fixture = new TestInstance();
        using SqliteStore store = fixture.Open();
        MemoryRecord claim = fixture
            .Memory(store)
            .CreateClaim(TestInstance.Fact(), TestInstance.User, null);
        string path = fixture.Client(store, "child");
        MemoryService memory = fixture.Memory(store, path);
        Assert.Equal(claim.Id, memory.Get(claim.Id).Id);
        Assert.Equal(
            "scope_boundary",
            Assert
                .Throws<SermofurException>(() => memory.Invalidate(claim.Id, "reason", "actor"))
                .Code
        );
        Assert.Equal(
            "scope_boundary",
            Assert
                .Throws<SermofurException>(() =>
                    memory.CreateEvidence(
                        new(claim.Id, EvidenceKind.SourceCode, "ref", "root"),
                        TestInstance.User,
                        null
                    )
                )
                .Code
        );
    }

    [Fact]
    public async Task ConcurrentWritesAreCompleteAndIdempotent()
    {
        using TestInstance fixture = new TestInstance();
        await Task.WhenAll(
            Enumerable
                .Range(0, 20)
                .Select(index =>
                    Task.Run(() =>
                        WriteAgainWhenBusy(() =>
                        {
                            using SqliteStore store = fixture.Open();
                            fixture
                                .Memory(store)
                                .CreateClaim(
                                    TestInstance.Fact("claim " + index),
                                    TestInstance.User,
                                    "key-" + index
                                );
                        })
                    )
                )
        );
        report.WriteLine(
            $"{busyRetries} replays across the 20 writes, after the 5 s wait for the writer"
        );
        Assert.True(
            busyRetries < 10,
            $"{busyRetries} replays across the 20 writes: the writer is held too long"
        );
        using SqliteStore read = fixture.Open(true);
        Assert.Equal(20, fixture.Memory(read).List().Count);
        Assert.All(
            fixture.Memory(read).List(),
            record => Assert.Single(fixture.Memory(read).Explain(record.Id).History)
        );
        Assert.Equal("healthy_with_warnings", new InstanceDoctor().Inspect(fixture.Root).Overall);
    }

    /// <summary>
    /// A connection waits 5 s for the writer, then SQLite reports busy (code 5); the CLI answers
    /// storage_busy and the command is to be run again. On a loaded runner some of 20 writers can
    /// pass that wait: such a write is run again, three attempts in all. An attempt that fails
    /// wrote nothing (one transaction), so a replay changes nothing. The replays are counted,
    /// reported and bounded by the test, so that a writer held too long still shows. The keys of
    /// this test are all different: it does not test the same key written twice at once.
    /// </summary>
    private void WriteAgainWhenBusy(Action write)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                write();
                return;
            }
            catch (Microsoft.Data.Sqlite.SqliteException exception)
                when (attempt < 3 && exception.SqliteErrorCode == 5)
            {
                Interlocked.Increment(ref busyRetries);
            }
        }
    }

    [Fact]
    public void ProjectionLossDoesNotLoseCanonicalDataAndExportRepairs()
    {
        using TestInstance fixture = new TestInstance();
        using SqliteStore store = fixture.Open();
        MemoryService memory = fixture.Memory(store);
        MemoryRecord record = memory.CreateClaim(TestInstance.Fact(), TestInstance.User, null);
        File.Delete(new MarkdownProjection(fixture.Root).PathFor(record));
        Assert.Equal(record, memory.Get(record.Id));
        Assert.Equal(
            "warning",
            new InstanceDoctor()
                .Inspect(fixture.Root)
                .Checks.Single(c => c.Name == "projections")
                .Status
        );
        memory.Export();
        Assert.True(new MarkdownProjection(fixture.Root).IsCurrent(record));
    }

    [Fact]
    public void InvalidInputsAndLlmPreferencesDoNotCreateRecords()
    {
        using TestInstance fixture = new TestInstance();
        using SqliteStore store = fixture.Open();
        MemoryService memory = fixture.Memory(store);
        Assert.Throws<SermofurException>(() =>
            memory.CreateClaim(TestInstance.Fact(" "), TestInstance.User, null)
        );
        Assert.Throws<SermofurException>(() =>
            memory.CreateRetex(new("event", "", "next"), TestInstance.User, null)
        );
        Assert.Throws<SermofurException>(() =>
            memory.CreateClaim(
                new("always", MemoryCategory.Preferences, Volatility.Stable),
                TestInstance.User with
                {
                    Origin = ActorKind.Llm,
                },
                null
            )
        );
        Assert.Empty(memory.List());
    }
}
