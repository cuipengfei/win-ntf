namespace WinNtf.Core.Docking;

/// <summary>
/// Thread-safe Floating Dock state machine driven by an injectable clock.
/// Every open root agent session renders as its own row and stays until it is
/// closed or goes stale; a legacy /notify adds a temporary repo row that expires
/// after shrink+retention seconds. The dock never fully hides: with nothing to
/// show it rests as an auto EdgeBar.
/// </summary>
public sealed class DockStateStore
{
    private const int MaxSeqHighWaterMarks = 4096;

    private readonly IClock _clock;
    private readonly object _gate = new();
    private AppConfig _config;
    private readonly Dictionary<string, RepoOwner> _repos = new(StringComparer.Ordinal);
    private DockMode _mode = DockMode.EdgeBar;
    private bool _edgeBarManual;
    private DateTimeOffset _lastExpandUtc;
    private DateTimeOffset _compactSinceUtc;
    private readonly Dictionary<(string RepoKey, string SessionId), long> _seqHighWaterMarks = new();

    public DockStateStore(AppConfig config, IClock clock)
    {
        _config = config;
        _clock = clock;
    }

    public void UpdateConfig(AppConfig config)
    {
        lock (_gate)
        {
            _config = config;
        }
    }

    public DockSnapshot RecordNotification(NormalizedNotification notification)
    {
        lock (_gate)
        {
            var now = _clock.UtcNow;
            Prune(now);
            var owner = GetOrCreateOwner(notification.Repo, now);
            // When the repo has root sessions, notify only wakes the existing list
            // without adding a row; otherwise, it adds a temporary row event.
            if (owner.Sessions.Count == 0)
            {
                owner.EventExpiries.Add(now + EventLifetime());
                owner.LastActiveUtc = now;
            }
            Wake(now);

            return BuildSnapshot(now);
        }
    }

    public DockSnapshot RecordState(StateReportRequest request)
    {
        lock (_gate)
        {
            var now = _clock.UtcNow;
            if (string.IsNullOrWhiteSpace(request.Repo))
            {
                throw new NotificationValidationException("repo is required");
            }

            if (string.IsNullOrWhiteSpace(request.SessionId))
            {
                throw new NotificationValidationException("sessionId is required");
            }

            var displayName = RepoNameNormalizer.NormalizeDisplayName(request.Repo, null);
            var repoKey = RepoNameNormalizer.NormalizeKey(displayName);

            // Child sessions never render as rows, so their reports are ignored.
            if (request.ParentSessionId is not null)
            {
                Prune(now);
                return BuildSnapshot(now);
            }

            // Seq is checked before touching any session so a late report can
            // never revive a removed session.
            if (request.Seq is long seq)
            {
                var key = (repoKey, request.SessionId);
                if (_seqHighWaterMarks.TryGetValue(key, out var highWater))
                {
                    if (seq <= highWater)
                    {
                        Prune(now);
                        return BuildSnapshot(now);
                    }
                }
                else if (_seqHighWaterMarks.Count >= MaxSeqHighWaterMarks)
                {
                    // Overflow of the watermark table behaves like a restart.
                    _seqHighWaterMarks.Clear();
                }

                _seqHighWaterMarks[key] = seq;
            }

            if (request.State == AgentSessionState.Closed)
            {
                if (_repos.TryGetValue(repoKey, out var existingOwner))
                {
                    existingOwner.Sessions.Remove(request.SessionId);
                }

                Prune(now);
                if (!HasRows())
                {
                    _mode = DockMode.EdgeBar;
                }
                return BuildSnapshot(now);
            }

            var owner = GetOrCreateOwnerByKey(repoKey, displayName, now);
            var isNew = !owner.Sessions.TryGetValue(request.SessionId, out var session);
            if (session is null)
            {
                session = new Session { SessionId = request.SessionId, State = request.State };
                owner.Sessions[request.SessionId] = session;
                // The session row replaces any pending legacy notify row for this repo.
                owner.EventExpiries.Clear();
            }

            session.LastActiveUtc = now;
            owner.LastActiveUtc = now;

            // Registration and state changes wake the dock; a same-state heartbeat
            // only renews liveness without restarting timers or reordering rows.
            if (isNew || session.State != request.State)
            {
                session.State = request.State;
                session.OrderStampUtc = now;
                Wake(now);
            }

            Prune(now);
            return BuildSnapshot(now);
        }
    }

    public DockSnapshot Tick() => GetSnapshot();

    public DockSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            var now = _clock.UtcNow;
            Prune(now);
            return BuildSnapshot(now);
        }
    }

    public DockSnapshot CollapseToEdgeBar()
    {
        lock (_gate)
        {
            var now = _clock.UtcNow;
            Prune(now);
            _mode = DockMode.EdgeBar;
            _edgeBarManual = true;
            return BuildSnapshot(now);
        }
    }

    public DockSnapshot ExpandFromEdgeBar()
    {
        lock (_gate)
        {
            var now = _clock.UtcNow;
            Prune(now);
            Expand(now);
            return BuildSnapshot(now);
        }
    }

    public DockSnapshot ToggleEdgeBar()
    {
        lock (_gate)
        {
            var now = _clock.UtcNow;
            Prune(now);
            if (_mode == DockMode.EdgeBar)
            {
                Expand(now);
            }
            else
            {
                _mode = DockMode.EdgeBar;
                _edgeBarManual = true;
            }

            return BuildSnapshot(now);
        }
    }

    public DockSnapshot DismissAll()
    {
        lock (_gate)
        {
            _repos.Clear();
            _seqHighWaterMarks.Clear();
            _mode = DockMode.EdgeBar;
            _edgeBarManual = false;
            return BuildSnapshot(_clock.UtcNow);
        }
    }

    private void Expand(DateTimeOffset now)
    {
        _mode = DockMode.Expanded;
        _edgeBarManual = false;
        _lastExpandUtc = now;
    }

    private void Wake(DateTimeOffset now)
    {
        // A manually collapsed EdgeBar only returns when the user clicks restore.
        if (_edgeBarManual)
        {
            return;
        }

        Expand(now);
    }

    private void Prune(DateTimeOffset now)
    {
        var hadRows = HasRows();
        var staleWindow = StaleWindow();
        foreach (var owner in _repos.Values)
        {
            owner.EventExpiries.RemoveAll(expiry => expiry <= now);
            var stale = owner.Sessions.Values
                .Where(session => now - session.LastActiveUtc >= staleWindow)
                .Select(session => session.SessionId)
                .ToList();
            foreach (var sessionId in stale)
            {
                owner.Sessions.Remove(sessionId);
            }
        }

        var empty = _repos.Values
            .Where(owner => owner.Sessions.Count == 0 && owner.EventExpiries.Count == 0)
            .Select(owner => owner.RepoKey)
            .ToList();
        foreach (var repoKey in empty)
        {
            _repos.Remove(repoKey);
        }

        if (hadRows && !HasRows())
        {
            _mode = DockMode.EdgeBar;
        }

        if (_mode == DockMode.Expanded && now - _lastExpandUtc >= ShrinkWindow())
        {
            if (HasRows())
            {
                _mode = DockMode.Compact;
                _compactSinceUtc = _lastExpandUtc + ShrinkWindow();
            }
            else
            {
                _mode = DockMode.EdgeBar;
                _edgeBarManual = false;
            }
        }
        if (_mode == DockMode.Compact
            && (!HasRows()
                || (now - _compactSinceUtc >= RetentionWindow() && !HasWorkingOrBlockedSessions())))
        {
            _mode = DockMode.EdgeBar;
            _edgeBarManual = false;
        }
    }

    private DockSnapshot BuildSnapshot(DateTimeOffset now)
    {
        var entries = new List<(AgentRowSnapshot Row, DateTimeOffset Stamp)>();
        foreach (var owner in _repos.Values)
        {
            foreach (var session in owner.Sessions.Values)
            {
                entries.Add((new AgentRowSnapshot(
                    owner.RepoKey,
                    owner.DisplayName,
                    session.SessionId,
                    session.State,
                    session.LastActiveUtc), session.OrderStampUtc));
            }

            if (owner.Sessions.Count == 0 && owner.EventExpiries.Count > 0)
            {
                entries.Add((new AgentRowSnapshot(
                    owner.RepoKey,
                    owner.DisplayName,
                    null,
                    AgentSessionState.Unknown,
                    owner.LastActiveUtc), owner.LastActiveUtc));
            }
        }

        var rows = entries
            .OrderByDescending(entry => IsUrgent(entry.Row.State) ? 1 : 0)
            .ThenByDescending(entry => entry.Stamp)
            .ThenBy(entry => entry.Row.RepoKey, StringComparer.Ordinal)
            .ThenBy(entry => entry.Row.SessionId ?? string.Empty, StringComparer.Ordinal)
            .Select(entry => entry.Row)
            .ToList();

        return new DockSnapshot(
            _mode,
            rows,
            NextTransitionUtc(now));
    }

    private DateTimeOffset? NextTransitionUtc(DateTimeOffset now)
    {
        DateTimeOffset? next = null;
        var staleWindow = StaleWindow();
        foreach (var owner in _repos.Values)
        {
            foreach (var expiry in owner.EventExpiries)
            {
                next = Earlier(next, expiry, now);
            }

            foreach (var session in owner.Sessions.Values)
            {
                next = Earlier(next, session.LastActiveUtc + staleWindow, now);
            }
        }

        if (_mode == DockMode.Expanded)
        {
            next = Earlier(next, _lastExpandUtc + ShrinkWindow(), now);
        }
        else if (_mode == DockMode.Compact && !HasWorkingOrBlockedSessions())
        {
            next = Earlier(next, _compactSinceUtc + RetentionWindow(), now);
        }

        return next;
    }

    private static DateTimeOffset? Earlier(DateTimeOffset? current, DateTimeOffset candidate, DateTimeOffset now) =>
        candidate <= now ? now : current is null || candidate < current ? candidate : current;

    private RepoOwner GetOrCreateOwner(string displayName, DateTimeOffset now)
    {
        displayName = RepoNameNormalizer.NormalizeDisplayName(displayName, null);
        var repoKey = RepoNameNormalizer.NormalizeKey(displayName);
        return GetOrCreateOwnerByKey(repoKey, displayName, now);
    }

    private RepoOwner GetOrCreateOwnerByKey(string repoKey, string displayName, DateTimeOffset now)
    {
        if (!_repos.TryGetValue(repoKey, out var owner))
        {
            owner = new RepoOwner { RepoKey = repoKey, DisplayName = displayName, LastActiveUtc = now };
            _repos[repoKey] = owner;
        }

        return owner;
    }

    private static bool IsUrgent(AgentSessionState state) =>
        state is AgentSessionState.Blocked or AgentSessionState.Error;

    private bool HasRows() =>
        _repos.Values.Any(owner => owner.Sessions.Count > 0 || owner.EventExpiries.Count > 0);

    private bool HasWorkingOrBlockedSessions() =>
        _repos.Values.Any(owner => owner.Sessions.Values.Any(
            session => session.State is AgentSessionState.Working or AgentSessionState.Blocked));

    private TimeSpan EventLifetime() => TimeSpan.FromSeconds((long)_config.ShrinkSeconds + _config.RetentionSeconds);

    private TimeSpan ShrinkWindow() => TimeSpan.FromSeconds(_config.ShrinkSeconds);

    private TimeSpan RetentionWindow() => TimeSpan.FromSeconds(_config.RetentionSeconds);

    private TimeSpan StaleWindow() => TimeSpan.FromSeconds(_config.StaleSessionSeconds);

    private sealed class RepoOwner
    {
        public string RepoKey = "";
        public string DisplayName = "";
        public DateTimeOffset LastActiveUtc;
        public List<DateTimeOffset> EventExpiries { get; } = new();
        public Dictionary<string, Session> Sessions { get; } = new(StringComparer.Ordinal);
    }

    private sealed class Session
    {
        public string SessionId = "";
        public AgentSessionState State;
        public DateTimeOffset LastActiveUtc;
        public DateTimeOffset OrderStampUtc;
    }
}
