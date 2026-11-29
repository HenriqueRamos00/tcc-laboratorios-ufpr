using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

using Portal.Application.Visibility;

namespace Portal.Application.ReportProjection;

public sealed record QueuedEquipment(CompanyScope Scope, string EquipmentKey);

public sealed record TakenEquipment(QueuedEquipment Equipment, bool OnlyIfMissing);

public sealed record RefreshProgress(bool Running, int Done, int Total)
{
    public static RefreshProgress Idle { get; } = new(false, 0, 0);
}

public sealed record EquipmentOutcome(int ReportsRead, bool Failed);

public sealed record GeneralEnqueue(RefreshProgress Progress, int Accepted, int Rejected)
{
    public static GeneralEnqueue Nothing { get; } = new(RefreshProgress.Idle, 0, 0);
}

public sealed record UserProgress(string UserKey, RefreshProgress Progress);

public sealed record FinishedRefresh(string UserKey, int Done, int Total, int ReportsRead, bool Failed);

public sealed record EquipmentCompletion(
    IReadOnlySet<string> Interested,
    IReadOnlyList<UserProgress> Advanced,
    IReadOnlyList<FinishedRefresh> Finished)
{
    public static EquipmentCompletion Nothing { get; } = new(ImmutableHashSet<string>.Empty, [], []);
}

public sealed class EquipmentRefreshQueue
{
    public const int DefaultCapacity = 20_000;

    private readonly int _capacity;
    private readonly SemaphoreSlim _slot = new(1, 1);
    private readonly SemaphoreSlim _work = new(0, 1);
    private readonly object _lock = new();
    private readonly LinkedList<QueuedEquipment> _first = new();
    private readonly LinkedList<QueuedEquipment> _last = new();
    private readonly Dictionary<QueuedEquipment, Entry> _entries = [];
    private readonly Dictionary<string, GeneralRefresh> _generals = new(StringComparer.Ordinal);
    private TaskCompletionSource<ReportLoadResult>? _daily;

    public EquipmentRefreshQueue(int capacity = DefaultCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);

        _capacity = capacity;
    }

    public bool IsOccupied => _slot.CurrentCount == 0;

    public IReadOnlyList<string> Waiting
    {
        get
        {
            lock (_lock)
            {
                return [.. _first.Concat(_last).Select(equipment => equipment.EquipmentKey)];
            }
        }
    }

    public bool TryOccupy() => _slot.Wait(0);

    public void Leave() => _slot.Release();

    public Task WaitForWorkAsync(CancellationToken cancellationToken) => _work.WaitAsync(cancellationToken);

    public IReadOnlyList<string> EnqueueFirst(
        string userKey,
        CompanyScope scope,
        IReadOnlyList<string> equipmentKeys,
        bool onlyIfMissing)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(equipmentKeys);

        if (string.IsNullOrWhiteSpace(userKey) || equipmentKeys.Count == 0) return [];

        lock (_lock)
        {
            List<string> accepted = [];

            for (int index = equipmentKeys.Count - 1; index >= 0; index--)
            {
                QueuedEquipment equipment = new(scope, equipmentKeys[index]);

                if (!_entries.TryGetValue(equipment, out Entry? entry))
                {
                    if (_entries.Count >= _capacity) continue;

                    entry = new Entry(onlyIfMissing) { Node = _first.AddFirst(equipment) };
                    _entries[equipment] = entry;
                }
                else if (entry.Node is LinkedListNode<QueuedEquipment> waiting)
                {
                    waiting.List!.Remove(waiting);
                    _first.AddFirst(waiting);
                    entry.OnlyIfMissing &= onlyIfMissing;
                }

                entry.Interested.Add(userKey);
                accepted.Add(equipment.EquipmentKey);
            }

            if (accepted.Count > 0) Wake();

            accepted.Reverse();

            return accepted;
        }
    }

    public GeneralEnqueue EnqueueLast(string userKey, CompanyScope scope, IReadOnlyList<string> equipmentKeys)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(equipmentKeys);

        if (string.IsNullOrWhiteSpace(userKey)) return GeneralEnqueue.Nothing;

        lock (_lock)
        {
            _generals.TryGetValue(userKey, out GeneralRefresh? general);
            int accepted = 0;
            int rejected = 0;

            foreach (string equipmentKey in equipmentKeys)
            {
                QueuedEquipment equipment = new(scope, equipmentKey);

                if (_generals.Values.Any(running => running.HasFinished(equipment))) continue;

                if (!_entries.TryGetValue(equipment, out Entry? entry))
                {
                    if (_entries.Count >= _capacity)
                    {
                        rejected++;
                        continue;
                    }

                    entry = new Entry(onlyIfMissing: true) { Node = _last.AddLast(equipment) };
                    _entries[equipment] = entry;
                }

                entry.Interested.Add(userKey);
                accepted++;

                general ??= new GeneralRefresh();
                general.Add(equipment);
            }

            if (general is null) return new GeneralEnqueue(RefreshProgress.Idle, accepted, rejected);

            _generals[userKey] = general;
            Wake();

            return new GeneralEnqueue(general.Progress, accepted, rejected);
        }
    }

    public Task<ReportLoadResult> EnqueueDaily()
    {
        lock (_lock)
        {
            _daily ??= new TaskCompletionSource<ReportLoadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Wake();

            return _daily.Task;
        }
    }

    public bool TryTakeEquipment([NotNullWhen(true)] out TakenEquipment? taken)
    {
        lock (_lock)
        {
            LinkedList<QueuedEquipment> lane = _first.Count > 0 ? _first : _last;

            if (lane.First is not LinkedListNode<QueuedEquipment> next)
            {
                taken = null;
                return false;
            }

            lane.RemoveFirst();

            Entry entry = _entries[next.Value];
            entry.Node = null;
            taken = new TakenEquipment(next.Value, entry.OnlyIfMissing);

            return true;
        }
    }

    public bool TryTakeDaily([NotNullWhen(true)] out TaskCompletionSource<ReportLoadResult>? daily)
    {
        lock (_lock)
        {
            daily = _daily;
            _daily = null;

            return daily is not null;
        }
    }

    public EquipmentCompletion Complete(QueuedEquipment equipment, EquipmentOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(equipment);
        ArgumentNullException.ThrowIfNull(outcome);

        lock (_lock)
        {
            if (!_entries.TryGetValue(equipment, out Entry? entry) || entry.Node is not null)
                return EquipmentCompletion.Nothing;

            _entries.Remove(equipment);

            List<UserProgress> advanced = [];
            List<FinishedRefresh> finished = [];

            foreach ((string userKey, GeneralRefresh general) in _generals.ToArray())
            {
                if (!general.Finish(equipment, outcome)) continue;

                if (general.Progress.Running)
                {
                    advanced.Add(new UserProgress(userKey, general.Progress));
                    continue;
                }

                _generals.Remove(userKey);
                finished.Add(new FinishedRefresh(
                    userKey, general.Done, general.Total, general.ReportsRead, general.Failed));
            }

            return new EquipmentCompletion(entry.Interested, advanced, finished);
        }
    }

    public RefreshProgress ProgressOf(string userKey)
    {
        lock (_lock)
        {
            return _generals.TryGetValue(userKey, out GeneralRefresh? general)
                ? general.Progress
                : RefreshProgress.Idle;
        }
    }

    private void Wake()
    {
        if (_work.CurrentCount == 0) _work.Release();
    }

    private sealed class Entry(bool onlyIfMissing)
    {
        public LinkedListNode<QueuedEquipment>? Node { get; set; }

        public bool OnlyIfMissing { get; set; } = onlyIfMissing;

        public HashSet<string> Interested { get; } = new(StringComparer.Ordinal);
    }

    private sealed class GeneralRefresh
    {
        private readonly HashSet<QueuedEquipment> _asked = [];
        private readonly HashSet<QueuedEquipment> _pending = [];

        public int Total => _asked.Count;

        public int Done => _asked.Count - _pending.Count;

        public int ReportsRead { get; private set; }

        public bool Failed { get; private set; }

        public RefreshProgress Progress => new(_pending.Count > 0, Done, Total);

        public void Add(QueuedEquipment equipment)
        {
            if (_asked.Add(equipment)) _pending.Add(equipment);
        }

        public bool HasFinished(QueuedEquipment equipment)
        {
            return _asked.Contains(equipment) && !_pending.Contains(equipment);
        }

        public bool Finish(QueuedEquipment equipment, EquipmentOutcome outcome)
        {
            if (!_pending.Remove(equipment)) return false;

            ReportsRead += outcome.ReportsRead;
            Failed |= outcome.Failed;

            return true;
        }
    }
}
