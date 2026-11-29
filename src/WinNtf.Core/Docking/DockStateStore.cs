namespace WinNtf.Core.Docking;

/// <summary>
/// Thread-safe Floating Dock state machine driven by an injectable clock.
/// Every reminder carries its own expiry; expired events decrement the badge one by one.
/// </summary>
public sealed class DockStateStore
{
    private const int MaxSeqHighWaterMarks = 4096;

    private readonly IClock _clock;
    private readonly object _gate = new();
    private AppConfig _config;
    private readonly Dictionary<string, RepoOwner> _repos = new(StringComparer.Ordinal);
    private DockMode _mode = DockMode.Hidden;
    private DateTimeOffset _lastExpandUtc;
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
            PruneExpired(now);
            var owner = GetOrCreateOwner(notification.Repo, now);
            owner.EventExpiries.Add(now + EventLifetime());
            owner.LastActiveUtc = now;
            ExpandIfVisible(now);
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

            var owner = GetOrCreateOwner(request.Repo, now);
            var session = GetOrCreateSession(owner, request);

            if (request.Seq is long seq)
            {
                var key = (owner.RepoKey, request.SessionId);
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

            session.LastUpdatedUtc = now;
            owner.LastActiveUtc = now;

            if (session.State == request.State)
            {
                Prune(now);
                return BuildSnapshot(now);
            }

            session.State = request.State;
            if (session.ParentSessionId is null)
            {
                ApplyRootTransition(owner, session, request.State, now);
            }

            Prune(now);
            return BuildSnapshot(now);
        }
    }

    public DockSnapshot Tick()
    {
        lock (_gate)
        {
            var now = _clock.UtcNow;
            Prune(now);
            return BuildSnapshot(now);
        }
    }

    public DockSnapshot GetSnapshot()
    {
        lock (_gate)
        {
            var now = _clock.UtcNow;
            Prune(now);
            return BuildSnapshot(now);
        }
    }

    private void PruneExpired(DateTimeOffset now)
    {
        foreach (var owner in _repos.Values)
        {
            owner.EventExpiries.RemoveAll(expiry => expiry <= now);
            foreach (var session in owner.Sessions.Values)
            {
                if (IsActive(session) && now - session.LastUpdatedUtc >= StaleWindow())
                {
                    session.State = AgentSessionState.Idle;
                }
            }
        }
    }

    private void Prune(DateTimeOffset now)
    {
        PruneExpired(now);
        var inactive = _repos.Values
            .Where(owner => owner.EventExpiries.Count == 0 && !owner.Sessions.Values.Any(IsActive))
            .Select(owner => owner.RepoKey)
            .ToList();
        foreach (var repoKey in inactive)
        {
            _repos.Remove(repoKey);
        }

        if (_repos.Count == 0)
        {
            _mode = DockMode.Hidden;
        }
        else if (_mode == DockMode.Expanded && now - _lastExpandUtc >= ShrinkWindow())
        {
            _mode = DockMode.Compact;
        }
    }

    public DockSnapshot CollapseToEdgeBar()
    {
        lock (_gate)
        {
            _mode = _repos.Count == 0 ? DockMode.Hidden : DockMode.EdgeBar;
            return BuildSnapshot(_clock.UtcNow);
        }
    }

    public DockSnapshot ExpandFromEdgeBar()
    {
        lock (_gate)
        {
            if (_repos.Count == 0)
            {
                _mode = DockMode.Hidden;
            }
            else
            {
                _mode = DockMode.Expanded;
                _lastExpandUtc = _clock.UtcNow;
            }

            return BuildSnapshot(_clock.UtcNow);
        }
    }

    public DockSnapshot ToggleEdgeBar()
    {
        lock (_gate)
        {
            if (_repos.Count == 0)
            {
                _mode = DockMode.Hidden;
            }
            else if (_mode == DockMode.EdgeBar)
            {
                _mode = DockMode.Expanded;
                _lastExpandUtc = _clock.UtcNow;
            }
            else
            {
                _mode = DockMode.EdgeBar;
            }

            return BuildSnapshot(_clock.UtcNow);
        }
    }

    public DockSnapshot DismissAll()
    {
        lock (_gate)
        {
            _repos.Clear();
            _seqHighWaterMarks.Clear();
            _mode = DockMode.Hidden;
            return BuildSnapshot(_clock.UtcNow);
        }
    }

    private void ApplyRootTransition(RepoOwner owner, Session session, AgentSessionState next, DateTimeOffset now)
    {
        if (next is AgentSessionState.Idle or AgentSessionState.Done or AgentSessionState.Error)
        {
            foreach (var child in owner.Sessions.Values.Where(s => s.ParentSessionId == session.SessionId))
            {
                child.State = next;
                child.LastUpdatedUtc = now;
            }
        }

        if (next is AgentSessionState.Blocked or AgentSessionState.Done or AgentSessionState.Error)
        {
            owner.EventExpiries.Add(now + EventLifetime());
            ExpandIfVisible(now);
        }
        else if (next == AgentSessionState.Working && _mode == DockMode.Hidden)
        {
            _mode = DockMode.Expanded;
            _lastExpandUtc = now;
        }
    }

    private void ExpandIfVisible(DateTimeOffset now)
    {
        if (_mode == DockMode.EdgeBar)
        {
            return;
        }

        _mode = DockMode.Expanded;
        _lastExpandUtc = now;
    }

    private RepoOwner GetOrCreateOwner(string displayName, DateTimeOffset now)
    {
        var normalized = RepoNameNormalizer.NormalizeDisplayName(displayName, null);
        var repoKey = RepoNameNormalizer.NormalizeKey(normalized);
        if (!_repos.TryGetValue(repoKey, out var owner))
        {
            owner = new RepoOwner { RepoKey = repoKey, DisplayName = normalized, LastActiveUtc = now };
            _repos[repoKey] = owner;
        }

        return owner;
    }

    private static Session GetOrCreateSession(RepoOwner owner, StateReportRequest request)
    {
        if (owner.Sessions.TryGetValue(request.SessionId, out var session))
        {
            return session;
        }

        session = new Session
        {
            SessionId = request.SessionId,
            State = AgentSessionState.Idle,
            ParentSessionId = request.ParentSessionId,
            LastUpdatedUtc = DateTimeOffset.MinValue
        };
        owner.Sessions[request.SessionId] = session;
        return session;
    }

    private DockSnapshot BuildSnapshot(DateTimeOffset now)
    {
        var ordered = _repos.Values
            .OrderBy(owner => IsUrgent(owner) ? 0 : 1)
            .ThenByDescending(owner => owner.LastActiveUtc)
            .ThenBy(owner => owner.RepoKey, StringComparer.Ordinal)
            .ToList();

        var repos = ordered
            .Take(_config.MaxVisible)
            .Select(owner => new RepoOwnerSnapshot(
                owner.RepoKey,
                owner.DisplayName,
                EffectiveState(owner),
                owner.EventExpiries.Count,
                owner.Sessions.Values.Count(IsActive),
                owner.LastActiveUtc,
                RootSessionStates(owner)))
            .ToList();

        return new DockSnapshot(
            _mode,
            repos,
            Math.Max(0, ordered.Count - _config.MaxVisible),
            NextTransitionUtc(now));
    }

    private DateTimeOffset? NextTransitionUtc(DateTimeOffset now)
    {
        DateTimeOffset? next = null;
        foreach (var owner in _repos.Values)
        {
            foreach (var expiry in owner.EventExpiries)
            {
                next = Earlier(next, expiry, now);
            }

            foreach (var session in owner.Sessions.Values.Where(IsActive))
            {
                next = Earlier(next, session.LastUpdatedUtc + StaleWindow(), now);
            }
        }

        if (_mode == DockMode.Expanded)
        {
            next = Earlier(next, _lastExpandUtc + ShrinkWindow(), now);
        }

        return next;
    }

    private static DateTimeOffset? Earlier(DateTimeOffset? current, DateTimeOffset candidate, DateTimeOffset now) =>
        candidate <= now ? now : current is null || candidate < current ? candidate : current;

    private static AgentSessionState EffectiveState(RepoOwner owner)
    {
        var state = AgentSessionState.Idle;
        foreach (var session in owner.Sessions.Values)
        {
            if (session.ParentSessionId is null && Priority(session.State) > Priority(state))
            {
                state = session.State;
            }
        }

        return state;
    }

    private static IReadOnlyList<AgentSessionState>? RootSessionStates(RepoOwner owner)
    {
        var states = owner.Sessions.Values
            .Where(session => session.ParentSessionId is null && session.State != AgentSessionState.Idle)
            .Select(session => session.State)
            .OrderByDescending(Priority)
            .ToList();
        return states.Count == 0 ? null : states;
    }

    private static bool IsUrgent(RepoOwner owner) =>
        EffectiveState(owner) is AgentSessionState.Error or AgentSessionState.Blocked;

    private static int Priority(AgentSessionState state) =>
        state switch
        {
            AgentSessionState.Idle => 0,
            AgentSessionState.Working => 1,
            AgentSessionState.Done => 2,
            AgentSessionState.Blocked => 3,
            AgentSessionState.Error => 4,
            _ => 0
        };

    private static bool IsActive(Session session) =>
        session.State is AgentSessionState.Working or AgentSessionState.Blocked;

    private TimeSpan EventLifetime() => TimeSpan.FromSeconds((long)_config.ShrinkSeconds + _config.RetentionSeconds);

    private TimeSpan ShrinkWindow() => TimeSpan.FromSeconds(_config.ShrinkSeconds);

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
        public DateTimeOffset LastUpdatedUtc;
        public string? ParentSessionId;
    }
}
