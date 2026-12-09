using System.Text;
using TiaMcpServer.Contracts.Project;
using TiaMcpServer.Safety.Pipeline;
using Xunit;

namespace TiaMcpServer.Tests.Safety.Pipeline;

public sealed class WritePreviewStoreTests
{
    private const string Tool = "open_project";
    private static readonly byte[] Request =
        "{\"projectPath\":\"C:/Projects/Test/Test.ap21\"}"u8.ToArray();
    private static readonly WritePreviewContext Context = At(revision: 0, epoch: 0);
    private readonly Clock _time = new();

    [Fact]
    public void PublicationMakesAnOwnedCopyOfTheRequestAvailable()
    {
        var store = new WritePreviewStore(_time);
        var input = Request.ToArray();
        var reservation = Assert.IsType<WritePreviewStore.Reservation>(
            store.TryReserve(Tool, input, Context)
        );
        Assert.Matches("^wp1_[A-Za-z0-9_-]{43}$", reservation.Id);
        Assert.Null(store.TryClaim(reservation.Id, Tool, Context));
        input.AsSpan().Fill(0);

        Assert.True(store.TryPublish(reservation, Context));
        store.Release(reservation);
        Assert.Null(store.TryClaim(reservation.Id, "create_project", Context));
        var claim = Assert.IsType<WritePreviewStore.Claim>(
            store.TryClaim(reservation.Id, Tool, Context)
        );
        Assert.Equal(reservation.Id, claim.Id);
        Assert.True(Request.AsSpan().SequenceEqual(claim.RequestUtf8.AsSpan()));
    }

    [Fact]
    public void ExpiryStartsAtPublicationAndIsAbsoluteDespiteAClaimAndWallClockChange()
    {
        var store = new WritePreviewStore(_time);
        var reservation = Assert.IsType<WritePreviewStore.Reservation>(
            store.TryReserve(Tool, Request, Context)
        );
        _time.Advance(TimeSpan.FromMinutes(11));
        Assert.True(store.TryPublish(reservation, Context));
        var almostExpired = TimeSpan.FromMinutes(10) - TimeSpan.FromTicks(1);
        _time.Advance(almostExpired);
        _time.UtcNow = DateTimeOffset.UtcNow.AddYears(1);

        var claim = Assert.IsType<WritePreviewStore.Claim>(
            store.TryClaim(reservation.Id, Tool, Context)
        );
        Assert.True(store.CanDispatch(claim, Context));
        _time.Advance(TimeSpan.FromTicks(1));
        Assert.False(store.CanDispatch(claim, Context));
        store.Complete(claim, WritePreviewDisposition.UnchangedDeclineOrCancel, Context);
        Assert.Null(store.TryClaim(reservation.Id, Tool, Context));
    }

    [Fact]
    public void ReservationsAndInFlightClaimsCountAgainstTheEntryLimit()
    {
        var store = new WritePreviewStore(_time);
        var inFlight = Claim(store, Publish(store));
        var reservations = Enumerable
            .Range(0, 15)
            .Select(_ =>
                Assert.IsType<WritePreviewStore.Reservation>(
                    store.TryReserve(Tool, Request, Context)
                )
            )
            .ToArray();

        Assert.Null(store.TryReserve(Tool, Request, Context));
        _time.Advance(TimeSpan.FromMinutes(10));
        Assert.False(store.CanDispatch(inFlight, Context));
        Assert.Null(store.TryReserve(Tool, Request, Context));
        store.Complete(inFlight, WritePreviewDisposition.Retire, Context);
        Assert.NotNull(store.TryReserve(Tool, Request, Context));

        store.Release(reservations[0]);
        Assert.NotNull(store.TryReserve(Tool, Request, Context));
    }

    [Fact]
    public void QuotaCountsExactUtf8BytesAndDoesNotEvictUnexpiredEntries()
    {
        const int byteLimit = 16_777_216;
        var store = new WritePreviewStore(_time);
        var large = Encoding.UTF8.GetBytes("\"" + new string('é', (byteLimit - 4) / 2) + "\"");
        var first = Assert.IsType<WritePreviewStore.Reservation>(
            store.TryReserve(Tool, large, Context)
        );
        Assert.True(store.TryPublish(first, Context));
        var remainder = Assert.IsType<WritePreviewStore.Reservation>(
            store.TryReserve(Tool, "{}"u8.ToArray(), Context)
        );

        Assert.Null(store.TryReserve(Tool, "0"u8.ToArray(), Context));
        var claim = Claim(store, first.Id);
        Assert.Null(store.TryReserve(Tool, "0"u8.ToArray(), Context));
        store.Complete(claim, WritePreviewDisposition.Retire, Context);
        Assert.NotNull(store.TryReserve(Tool, "0"u8.ToArray(), Context));
        store.Release(remainder);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExpiredOrStalePublishedEntriesFreeCapacity(bool expire)
    {
        var store = new WritePreviewStore(_time);
        var oldIds = Enumerable.Range(0, 16).Select(_ => Publish(store)).ToArray();
        Assert.Null(store.TryReserve(Tool, Request, Context));
        if (expire)
        {
            _time.Advance(TimeSpan.FromMinutes(10));
        }

        var current = expire ? Context : At(revision: 1, epoch: 0);
        Assert.NotNull(store.TryReserve(Tool, Request, current));
        Assert.All(oldIds, id => Assert.Null(store.TryClaim(id, Tool, current)));
    }

    [Fact]
    public void OlderContextCannotPruneNewerEntries()
    {
        var store = new WritePreviewStore(_time);
        var current = At(revision: 1, epoch: 0);
        var currentEntry = Assert.IsType<WritePreviewStore.Reservation>(
            store.TryReserve(Tool, Request, current)
        );
        Assert.True(store.TryPublish(currentEntry, current));
        Assert.Null(store.TryClaim(currentEntry.Id, Tool, Context));
        Assert.NotNull(store.TryClaim(currentEntry.Id, Tool, current));
    }

    [Fact]
    public void PublicationAndDispatchRejectRuntimeOrBindingChanges()
    {
        var store = new WritePreviewStore(_time);
        var reservation = Assert.IsType<WritePreviewStore.Reservation>(
            store.TryReserve(Tool, Request, Context)
        );
        Assert.False(store.TryPublish(reservation, At(revision: 0, epoch: 1)));
        store.Release(reservation);

        var claim = Claim(store, Publish(store));
        Assert.True(store.CanDispatch(claim, At(revision: 0, epoch: 0)));
        Assert.False(store.CanDispatch(claim, At(revision: 1, epoch: 0)));
        Assert.False(store.CanDispatch(claim, At(revision: 0, epoch: 1)));
        store.Complete(
            claim,
            WritePreviewDisposition.UnchangedDeclineOrCancel,
            At(revision: 0, epoch: 1)
        );
        Assert.Null(store.TryClaim(claim.Id, Tool, Context));
    }

    [Fact]
    public async Task OnlyOneConcurrentApplyCanClaimAnId()
    {
        var store = new WritePreviewStore(_time);
        var id = Publish(store);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = Enumerable
            .Range(0, 16)
            .Select(async _ =>
            {
                await start.Task;
                return store.TryClaim(id, Tool, Context);
            })
            .ToArray();

        start.SetResult();
        var results = await Task.WhenAll(attempts);
        Assert.Single(results.OfType<WritePreviewStore.Claim>());
    }

    [Fact]
    public void DeclinePreservesFailureCountAndAnOldClaimCannotCompleteTheNewClaim()
    {
        var store = new WritePreviewStore(_time);
        var id = Publish(store);
        var first = Claim(store, id);
        store.Complete(first, WritePreviewDisposition.NoChangeFailure, Context);
        var declined = Claim(store, id);
        store.Complete(first, WritePreviewDisposition.Retire, Context);
        Assert.False(store.CanDispatch(first, Context));
        Assert.True(store.CanDispatch(declined, Context));
        store.Complete(declined, WritePreviewDisposition.UnchangedDeclineOrCancel, Context);
        var second = Claim(store, id);

        store.Complete(second, WritePreviewDisposition.NoChangeFailure, Context);
        Assert.Null(store.TryClaim(id, Tool, Context));
    }

    [Fact]
    public void RetiringAClaimRemovesItsIdImmediately()
    {
        var store = new WritePreviewStore(_time);
        var claim = Claim(store, Publish(store));
        store.Complete(claim, WritePreviewDisposition.Retire, Context);

        Assert.False(store.CanDispatch(claim, Context));
        Assert.Null(store.TryClaim(claim.Id, Tool, Context));
    }

    private static WritePreviewContext At(long revision, long epoch) =>
        new(
            new ProjectBindingSnapshot(
                ProjectBindingSnapshot.UnboundState,
                "unbound",
                revision,
                projectPath: null,
                workerSessionId: null,
                sessionGeneration: null,
                portalProcessId: null,
                invalidatedReason: null
            ),
            epoch
        );

    private static string Publish(WritePreviewStore store)
    {
        var reservation = Assert.IsType<WritePreviewStore.Reservation>(
            store.TryReserve(Tool, Request, Context)
        );
        Assert.True(store.TryPublish(reservation, Context));
        return reservation.Id;
    }

    private static WritePreviewStore.Claim Claim(WritePreviewStore store, string id) =>
        Assert.IsType<WritePreviewStore.Claim>(store.TryClaim(id, Tool, Context));

    private sealed class Clock : TimeProvider
    {
        private long _timestamp;

        internal DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UnixEpoch;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => UtcNow;

        public override long GetTimestamp() => _timestamp;

        internal void Advance(TimeSpan span) => _timestamp += span.Ticks;
    }
}
