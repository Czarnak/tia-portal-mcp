using System.Buffers.Text;
using System.Collections.Immutable;
using System.Security.Cryptography;
using TiaMcpServer.Contracts.Project;

namespace TiaMcpServer.Safety.Pipeline;

internal readonly record struct WritePreviewContext(
    ProjectBindingSnapshot Binding,
    long RuntimeEpoch
)
{
    internal bool SameContext(WritePreviewContext other) =>
        RuntimeEpoch == other.RuntimeEpoch && Binding.SameBinding(other.Binding);

    internal bool IsOlderThan(WritePreviewContext other) =>
        RuntimeEpoch < other.RuntimeEpoch
        || (RuntimeEpoch == other.RuntimeEpoch && Binding.Revision < other.Binding.Revision);
}

internal enum WritePreviewDisposition
{
    Retire,
    NoChangeFailure,
    UnchangedDeclineOrCancel,
}

/// <summary>Holds the original canonical requests for short-lived host preview references.</summary>
internal sealed class WritePreviewStore(TimeProvider time)
{
    private const int MaxEntries = 16;
    private const int MaxRequestBytes = 16_777_216;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private int _requestBytes;

    internal sealed record Reservation(string Id);

    internal sealed record Claim(string Id, ImmutableArray<byte> RequestUtf8);

    private sealed class Entry(
        Reservation reservation,
        string toolName,
        ImmutableArray<byte> requestUtf8,
        WritePreviewContext context
    )
    {
        internal Reservation Reservation { get; } = reservation;
        internal string ToolName { get; } = toolName;
        internal ImmutableArray<byte> RequestUtf8 { get; } = requestUtf8;
        internal WritePreviewContext Context { get; } = context;
        internal long? PublishedAt { get; set; }
        internal Claim? ActiveClaim { get; set; }
        internal bool FailedWithoutChange { get; set; }
    }

    internal Reservation? TryReserve(
        string toolName,
        byte[] requestUtf8,
        WritePreviewContext context
    )
    {
        lock (_gate)
        {
            Prune(context, time.GetTimestamp());
            if (
                _entries.Count >= MaxEntries
                || requestUtf8.Length > MaxRequestBytes - _requestBytes
            )
            {
                return null;
            }

            string id;
            do
            {
                id = "wp1_" + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
            } while (_entries.ContainsKey(id));

            var reservation = new Reservation(id);
            _entries.Add(
                id,
                new Entry(reservation, toolName, ImmutableArray.CreateRange(requestUtf8), context)
            );
            _requestBytes += requestUtf8.Length;
            return reservation;
        }
    }

    internal bool TryPublish(Reservation reservation, WritePreviewContext current)
    {
        lock (_gate)
        {
            if (
                FindReservation(reservation) is not { PublishedAt: null } entry
                || !entry.Context.SameContext(current)
            )
            {
                return false;
            }

            entry.PublishedAt = time.GetTimestamp();
            return true;
        }
    }

    internal void Release(Reservation reservation)
    {
        lock (_gate)
        {
            if (FindReservation(reservation) is { PublishedAt: null } entry)
            {
                Remove(entry);
            }
        }
    }

    internal Claim? TryClaim(string id, string toolName, WritePreviewContext current)
    {
        lock (_gate)
        {
            var now = time.GetTimestamp();
            Prune(current, now);
            if (
                !_entries.TryGetValue(id, out var entry)
                || entry.ActiveClaim is not null
                || !string.Equals(entry.ToolName, toolName, StringComparison.Ordinal)
                || !IsLive(entry, current, now)
            )
            {
                return null;
            }

            var claim = new Claim(id, entry.RequestUtf8);
            entry.ActiveClaim = claim;
            return claim;
        }
    }

    internal bool CanDispatch(Claim claim, WritePreviewContext current)
    {
        lock (_gate)
        {
            return FindClaim(claim) is { } entry && IsLive(entry, current, time.GetTimestamp());
        }
    }

    internal void Complete(
        Claim claim,
        WritePreviewDisposition disposition,
        WritePreviewContext current
    )
    {
        lock (_gate)
        {
            if (FindClaim(claim) is not { } entry)
            {
                return;
            }

            var canRetry = disposition switch
            {
                WritePreviewDisposition.NoChangeFailure => !entry.FailedWithoutChange,
                WritePreviewDisposition.UnchangedDeclineOrCancel => true,
                _ => false,
            };
            if (!canRetry || !IsLive(entry, current, time.GetTimestamp()))
            {
                Remove(entry);
                return;
            }

            entry.FailedWithoutChange |= disposition == WritePreviewDisposition.NoChangeFailure;
            entry.ActiveClaim = null;
        }
    }

    private Entry? FindReservation(Reservation reservation) =>
        _entries.TryGetValue(reservation.Id, out var entry)
        && ReferenceEquals(entry.Reservation, reservation)
            ? entry
            : null;

    private Entry? FindClaim(Claim claim) =>
        _entries.TryGetValue(claim.Id, out var entry) && ReferenceEquals(entry.ActiveClaim, claim)
            ? entry
            : null;

    private bool IsLive(Entry entry, WritePreviewContext current, long now) =>
        entry.PublishedAt is { } published
        && time.GetElapsedTime(published, now) < Lifetime
        && entry.Context.SameContext(current);

    private void Prune(WritePreviewContext current, long now)
    {
        // A caller can present an older snapshot after a newer preview has been published.
        // Only a provably superseded context can reclaim another caller's capacity.
        var reclaimable = _entries
            .Values.Where(entry =>
                entry.ActiveClaim is null
                && entry.PublishedAt is { } published
                && (
                    time.GetElapsedTime(published, now) >= Lifetime
                    || entry.Context.IsOlderThan(current)
                )
            )
            .ToArray();
        foreach (var entry in reclaimable)
        {
            Remove(entry);
        }
    }

    private void Remove(Entry entry)
    {
        _entries.Remove(entry.Reservation.Id);
        _requestBytes -= entry.RequestUtf8.Length;
    }
}
