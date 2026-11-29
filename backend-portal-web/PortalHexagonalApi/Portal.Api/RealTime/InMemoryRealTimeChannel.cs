using System.Threading.Channels;

using Portal.Application.Visibility;

namespace Portal.Api.RealTime;

public sealed class RealTimeOptions
{
    public const string SectionName = "RealTime";

    public int PingIntervalSeconds { get; set; } = 20;

    public int MaxDurationMinutes { get; set; } = 30;

    public int MaxConnectionsPerUser { get; set; } = 5;

    public int HistorySize { get; set; } = 200;

    public int CapacityPerConnection { get; set; } = 100;
}

public sealed record RealTimeEvent(long Id, string Name, string DataJson)
{
    public static readonly RealTimeEvent Reload = new(0, "recarregar", string.Empty);
}

public sealed record RealTimeResume(bool MustReload, IReadOnlyList<RealTimeEvent> Missed);

public sealed class RealTimeSubscription : IDisposable
{
    private readonly Action _release;
    private int _released;

    internal RealTimeSubscription(ChannelReader<RealTimeEvent> events, RealTimeResume resume, Action release)
    {
        Events = events;
        Resume = resume;
        _release = release;
    }

    public ChannelReader<RealTimeEvent> Events { get; }

    public RealTimeResume Resume { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0) _release();
    }
}

public sealed class InMemoryRealTimeChannel
{
    private static readonly IReadOnlySet<string> EmptySet = new HashSet<string>(StringComparer.Ordinal);

    private readonly int _historySize;
    private readonly int _maxPerUser;
    private readonly int _capacityPerConnection;
    private readonly object _lock = new();
    private readonly LinkedList<Published> _history = new();
    private readonly Dictionary<Guid, Subscriber> _subscribers = [];
    private long _lastId;

    public InMemoryRealTimeChannel(RealTimeOptions options)
    {
        _historySize = Math.Max(1, options.HistorySize);
        _maxPerUser = Math.Max(1, options.MaxConnectionsPerUser);
        _capacityPerConnection = Math.Max(1, options.CapacityPerConnection);
    }

    public RealTimeSubscription? TryOpen(string userKey, CompanyScope scope, long lastEventReceived)
    {
        ArgumentNullException.ThrowIfNull(scope);

        Audience listener = new(userKey, scope);
        Channel<RealTimeEvent> channel = Channel.CreateBounded<RealTimeEvent>(
            new BoundedChannelOptions(_capacityPerConnection)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait
            });
        Guid id = Guid.NewGuid();

        lock (_lock)
        {
            int open = _subscribers.Values.Count(subscriber =>
                string.Equals(subscriber.UserKey, userKey, StringComparison.Ordinal));

            if (open >= _maxPerUser) return null;

            RealTimeResume resume = ResumeOf(listener, lastEventReceived);
            _subscribers[id] = new Subscriber(userKey, listener, channel.Writer);

            return new RealTimeSubscription(channel.Reader, resume, () => Release(id, channel.Writer));
        }
    }

    public void Publish(string name, string dataJson, IReadOnlySet<string> userKeys)
    {
        Publish(name, dataJson, userKeys, EmptySet);
    }

    public void Publish(string name, string dataJson, IReadOnlySet<string> userKeys, IReadOnlySet<string> cnpjs)
    {
        ArgumentNullException.ThrowIfNull(userKeys);
        ArgumentNullException.ThrowIfNull(cnpjs);

        string safeName = WithoutLineBreaks(name);
        string safeData = WithoutLineBreaks(dataJson);

        lock (_lock)
        {
            RealTimeEvent published = new(++_lastId, safeName, safeData);
            Published record = new(published, userKeys, cnpjs);
            _history.AddLast(record);

            while (_history.Count > _historySize) _history.RemoveFirst();

            foreach (Subscriber subscriber in _subscribers.Values)
            {
                if (!record.IsFor(subscriber.Listener)) continue;

                if (!subscriber.Writer.TryWrite(published)) subscriber.Writer.TryComplete();
            }
        }
    }

    private RealTimeResume ResumeOf(Audience listener, long lastEventReceived)
    {
        if (lastEventReceived <= 0) return new RealTimeResume(false, []);

        if (lastEventReceived > _lastId
            || _history.Count == 0
            || _history.First!.Value.Event.Id > lastEventReceived + 1)
            return new RealTimeResume(true, []);

        return new RealTimeResume(
            false,
            [.. _history
                .Where(published => published.Event.Id > lastEventReceived && published.IsFor(listener))
                .Select(published => published.Event)]);
    }

    private void Release(Guid id, ChannelWriter<RealTimeEvent> writer)
    {
        lock (_lock)
        {
            _subscribers.Remove(id);
        }

        writer.TryComplete();
    }

    private static string WithoutLineBreaks(string text)
    {
        return string.IsNullOrEmpty(text) ? text : text.Replace('\r', ' ').Replace('\n', ' ');
    }

    private sealed record Audience(string UserKey, CompanyScope Scope);

    private sealed record Subscriber(string UserKey, Audience Listener, ChannelWriter<RealTimeEvent> Writer);

    private sealed record Published(RealTimeEvent Event, IReadOnlySet<string> UserKeys, IReadOnlySet<string> Cnpjs)
    {
        public bool IsFor(Audience listener)
        {
            return UserKeys.Contains(listener.UserKey) || listener.Scope.Cnpjs.Any(Cnpjs.Contains);
        }
    }
}
