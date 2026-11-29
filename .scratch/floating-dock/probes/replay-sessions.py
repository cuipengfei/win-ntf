import argparse
import bisect
from collections import Counter, defaultdict, deque
from datetime import datetime, timezone
import heapq
import itertools
import json
import math
from pathlib import Path
import time


ACTIVE = {"working", "blocked"}
BADGE = {"blocked", "done", "error"}


def timestamp(value):
    if isinstance(value, (int, float)) and not isinstance(value, bool):
        return value / 1000 if value > 100_000_000_000 else float(value)
    if isinstance(value, str):
        try:
            parsed = datetime.fromisoformat(value.replace("Z", "+00:00"))
            return parsed.replace(tzinfo=parsed.tzinfo or timezone.utc).timestamp()
        except ValueError:
            pass
    return None


def utc(value):
    return datetime.fromtimestamp(value, timezone.utc).isoformat(timespec="seconds")


def distribution(values):
    values = sorted(values)
    if not values:
        return "n=0；不可估计"
    def quantile(q):
        index = (len(values) - 1) * q
        low = int(index)
        high = min(low + 1, len(values) - 1)
        return values[low] + (values[high] - values[low]) * (index - low)
    return "n={:,}；p50={:.2f} / p90={:.2f} / p95={:.2f} / max={:.2f}".format(
        len(values), quantile(.5), quantile(.9), quantile(.95), values[-1])


def header(path):
    # journal/tool-calls JSONL 不是会话；仅接受真实 session header。
    with path.open(encoding="utf-8") as stream:
        for _ in range(16):
            line = stream.readline()
            if not line:
                break
            try:
                record = json.loads(line)
            except json.JSONDecodeError:
                continue
            if isinstance(record, dict) and record.get("type") == "session":
                return record
    return None


def discover(root, cutoff, end, limit):
    candidates = []
    counts = Counter()
    mappings = Counter()
    for path in root.rglob("*.jsonl"):
        stat = path.stat()
        if not stat.st_size or stat.st_mtime < cutoff:
            continue
        counts["recent_nonempty_jsonl"] += 1
        record = header(path)
        if not record:
            counts["non_session_jsonl"] += 1
            continue
        cwd = record.get("cwd")
        if not isinstance(cwd, str) or not cwd:
            counts["missing_cwd"] += 1
            continue
        directory = path.relative_to(root).parts[0]
        full = "-" + cwd.strip("/").replace("/", "-")
        try:
            relative = "-" + str(Path(cwd).relative_to(Path.home())).replace("/", "-")
        except ValueError:
            relative = None
        if directory == full:
            mappings["完整 cwd 的 slash→hyphen 编码"] += 1
        elif directory == relative:
            mappings["去除 home 前缀的 cwd 编码"] += 1
        else:
            mappings["其他编码；使用 header.cwd 而不猜目录"] += 1
        if record.get("parentSession"):
            counts["child_sessions"] += 1
            continue
        counts["root_sessions"] += 1
        candidates.append((min(stat.st_mtime, end), str(path), path, record))
    candidates.sort(key=lambda item: (item[0], item[1]))
    if len(candidates) > limit:
        # shortcut: 按修改时间等距抽样，不能恢复未选会话的真实并行峰值；需要全量时提高 --files。
        indices = [round(i * (len(candidates) - 1) / (limit - 1)) for i in range(limit)]
        candidates = [candidates[i] for i in indices]
    return candidates, counts, mappings


def read_events(candidates, cutoff, end):
    events = []
    activity = []
    counters = Counter()
    types = Counter()
    customs = Counter()
    repos = {}
    session_aliases = {}
    record_span = []
    generation_durations = []
    source_days = Counter()
    sources = []
    for _, _, path, h in candidates:
        cwd = str(Path(h["cwd"]))
        repo = repos.setdefault(cwd, len(repos) + 1)
        identity = str(h.get("id") or path)
        session = session_aliases.setdefault(identity, len(session_aliases) + 1)
        sources.append((repo, session))
        source_days[datetime.fromtimestamp(path.stat().st_mtime, timezone.utc).date().isoformat()] += 1
        seen = set()
        with path.open(encoding="utf-8") as stream:
            for line in stream:
                try:
                    r = json.loads(line)
                except json.JSONDecodeError:
                    counters["invalid_json_lines"] += 1
                    continue
                if not isinstance(r, dict):
                    counters["non_object_lines"] += 1
                    continue
                record_id = r.get("id")
                if record_id and record_id in seen:
                    counters["duplicate_record_ids"] += 1
                    continue
                if record_id:
                    seen.add(record_id)
                types[r.get("type", "unknown")] += 1
                t = timestamp(r.get("timestamp"))
                m = r.get("message")
                if not isinstance(m, dict):
                    m = {}
                if t is None:
                    t = timestamp(m.get("timestamp"))
                if t is None or t > end:
                    continue
                in_range = t >= cutoff
                if in_range:
                    record_span.append(t)
                    counters["timestamped_records"] += 1
                kind = None
                detail = None
                if r.get("type") == "message":
                    role = m.get("role")
                    if in_range:
                        counters["role_" + str(role)] += 1
                    if role == "user":
                        if m.get("synthetic") is True:
                            if in_range:
                                counters["synthetic_user_ignored"] += 1
                        else:
                            kind = "input"
                            t = timestamp(m.get("timestamp")) or t
                            detail = bool(m.get("steering"))
                            if in_range:
                                counters["real_user_messages"] += 1
                    elif role == "assistant":
                        start = timestamp(m.get("timestamp")) or t
                        events.append((start, "model_start", repo, session, None))
                        stop = m.get("stopReason")
                        finish = timestamp(m.get("completedAt")) or t
                        kind = "assistant_end"
                        t = max(start, finish)
                        detail = stop
                        if in_range:
                            counters["assistant_stop_" + str(stop)] += 1
                            counters["retry_recovery_messages"] += bool(m.get("retryRecovery"))
                            counters["lifecycle_flags_present"] += any(k in m for k in ("willContinue", "awaitingAsyncWork"))
                            duration = m.get("duration")
                            if isinstance(duration, (int, float)) and not isinstance(duration, bool) and math.isfinite(duration) and duration >= 0:
                                generation_durations.append(duration / 1000)
                    elif role == "toolResult":
                        if in_range:
                            counters["tool_results"] += 1
                            counters["tool_result_errors"] += m.get("isError") is True
                        if m.get("toolName") == "ask":
                            kind = "ask_end"
                            detail = m.get("toolCallId")
                        if in_range:
                            activity.append((t, repo, session))
                elif r.get("type") == "custom":
                    ct = r.get("customType")
                    data = r.get("data")
                    if not isinstance(data, dict):
                        data = {}
                    if in_range:
                        customs[ct] += 1
                    if ct == "tool_execution_start":
                        if in_range:
                            counters["tool_starts"] += 1
                            activity.append((t, repo, session))
                        if data.get("toolName") == "ask":
                            kind = "ask_start"
                            detail = data.get("toolCallId")
                            t = timestamp(data.get("startedAt")) or t
                            if in_range:
                                counters["ask_calls"] += 1
                    elif ct == "session_exit":
                        kind = "exit"
                    elif ct in ("auto_retry_start", "auto_retry_end", "agent_start", "agent_end", "turn_start", "tool_approval_requested", "tool_approval_resolved", "plan_review_requested", "plan_review_resolved"):
                        if in_range:
                            counters["explicit_lifecycle_records"] += 1
                elif r.get("type") == "model_usage" and in_range:
                    counters["model_usage_records"] += 1
                    counters["model_usage_errors"] += r.get("stopReason") == "error"
                if kind and t <= end:
                    events.append((t, kind, repo, session, detail))
                    if t >= cutoff:
                        activity.append((t, repo, session))
    return events, activity, counters, types, customs, repos, sources, record_span, source_days, generation_durations


def reconstruct(events, cutoff, end):
    groups = defaultdict(list)
    for event in events:
        groups[event[3]].append(event)
    states = []
    episodes = []
    counts = Counter()
    for session, stream in groups.items():
        stream.sort(key=lambda event: event[0])
        state = "idle"
        active_start = None
        left_censored = False
        asks = set()
        repo = stream[0][2]
        future_agent = [False] * len(stream)
        next_kind = None
        for i in range(len(stream) - 1, -1, -1):
            future_agent[i] = next_kind == "model_start"
            if stream[i][1] in ("model_start", "input", "exit"):
                next_kind = stream[i][1]
        def emit(t, target):
            nonlocal state, active_start, left_censored
            if target in ACTIVE and state not in ACTIVE:
                active_start = t
                left_censored = t < cutoff
            if target not in ACTIVE and state in ACTIVE:
                finish = min(t, end)
                if finish > max(active_start, cutoff):
                    episodes.append((max(active_start, cutoff), finish, repo, session, left_censored, False))
                active_start = None
            state = target
            if cutoff <= t <= end:
                states.append((t, repo, session, target))
        for i, (t, kind, _, _, detail) in enumerate(stream):
            if t > end:
                continue
            if t >= cutoff and not any(e[2] == session for e in states[-1:]) and active_start is not None and active_start < cutoff:
                # 首个窗口内事件之前，恢复窗口左边界已有活跃状态。
                if not any(s[2] == session for s in states):
                    states.append((cutoff, repo, session, state))
            if kind in ("input", "model_start"):
                if kind == "model_start" and state not in ACTIVE and t >= cutoff:
                    counts["inferred_model_only_starts"] += 1
                emit(t, "blocked" if asks else "working")
            elif kind == "ask_start":
                asks.add(detail or ("unknown", i))
                emit(t, "blocked")
            elif kind == "ask_end":
                if detail in asks:
                    asks.remove(detail)
                elif asks:
                    asks.pop()
                else:
                    counts["unmatched_ask_ends"] += t >= cutoff
                if not asks and state in ACTIVE:
                    emit(t, "working")
            elif kind == "assistant_end":
                if detail == "stop":
                    asks.clear()
                    emit(t, "done")
                elif detail == "error":
                    if future_agent[i]:
                        if t >= cutoff:
                            counts["recoverable_assistant_errors"] += 1
                        emit(t, "blocked" if asks else "working")
                    else:
                        asks.clear()
                        emit(t, "error")
                elif detail == "aborted":
                    asks.clear()
                    emit(t, "idle")
            elif kind == "exit":
                asks.clear()
                emit(t, "idle")
        if active_start is not None:
            last = min(stream[-1][0], end)
            if last > max(active_start, cutoff):
                episodes.append((max(active_start, cutoff), last, repo, session, left_censored, True))
                counts["right_censored_episodes"] += 1
            if last >= cutoff:
                # 右删失边界只停止外推，不伪装成观察到的 agent_end。
                states.append((last, repo, session, "idle"))
    states.sort(key=lambda event: event[0])
    return states, episodes, counts


def union_seconds(intervals):
    total = 0
    finish = None
    for start, stop in sorted(intervals):
        if finish is None or start > finish:
            total += stop - start
            finish = stop
        elif stop > finish:
            total += stop - finish
            finish = stop
    return total


def window_stats(activity, width):
    activity = sorted(activity)
    if not activity:
        return [], [], 0
    queue = deque()
    repos = Counter()
    sessions = Counter()
    result = []
    concurrency = []
    cursor = 0
    first = int(activity[0][0] // 60) * 60
    last = int((activity[-1][0] + width) // 60) * 60
    for t in range(first, last + 1, 60):
        while cursor < len(activity) and activity[cursor][0] <= t:
            item = activity[cursor]
            queue.append(item)
            repos[item[1]] += 1
            sessions[item[1:]] += 1
            cursor += 1
        while queue and queue[0][0] <= t - width:
            item = queue.popleft()
            repos[item[1]] -= 1
            sessions[item[1:]] -= 1
            if not repos[item[1]]:
                del repos[item[1]]
            if not sessions[item[1:]]:
                del sessions[item[1:]]
        result.append(len(repos))
        per_repo = Counter(repo for repo, _ in sessions)
        concurrency.extend(per_repo.values())
    return [v for v in result if v], concurrency, len(result)


class DockStateStore:
    def __init__(self, shrink, retention, coalesce, stale, heartbeat):
        self.shrink = shrink
        self.ttl = shrink + retention
        self.coalesce = coalesce
        self.stale = stale
        self.heartbeat = heartbeat
        self.queue = []
        self.serial = itertools.count()
        self.sessions = {}
        self.desired = {}
        self.active = Counter()
        self.badges = Counter()
        self.visible = set()
        self.visual_at = {}
        self.expanded = False
        self.expanded_at = None
        self.shrink_version = 0
        self.metrics = Counter()

    def schedule(self, t, kind, payload):
        # 精确边界：expiry/shrink 在同刻真实上报之前执行。
        priority = 0 if kind in ("expire_badge", "stale", "shrink") else 1
        heapq.heappush(self.queue, (t, priority, next(self.serial), kind, payload))

    def update_visibility(self, repo, t):
        if self.active[repo] or self.badges[repo]:
            self.visible.add(repo)
        else:
            self.visible.discard(repo)
        self.metrics["max_repos"] = max(self.metrics["max_repos"], len(self.visible))
        if not self.visible and self.expanded:
            self.metrics["expanded_seconds"] += t - self.expanded_at
            self.expanded = False

    def signal(self, repo, t):
        if self.coalesce and t - self.visual_at.get(repo, float("-inf")) < self.coalesce:
            self.metrics["coalesced_visual_signals"] += 1
            return
        self.visual_at[repo] = t
        if not self.expanded:
            if len(self.visible) == 1 and self.metrics.get("was_hidden", False):
                self.metrics["hidden_opens"] += 1
            else:
                self.metrics["compact_reopens"] += 1
            self.expanded = True
            self.expanded_at = t
        self.shrink_version += 1
        self.schedule(t + self.shrink, "shrink", self.shrink_version)

    def report(self, t, repo, session, state, real=True):
        key = (repo, session)
        previous = self.sessions.get(key, ("idle", None, 0))
        if real:
            self.desired[key] = state
        revision = previous[2] + 1
        self.sessions[key] = (state, t, revision)
        changed = previous[0] != state
        if changed:
            self.active[repo] += int(state in ACTIVE) - int(previous[0] in ACTIVE)
            if state in BADGE:
                self.badges[repo] += 1
                self.metrics["reminders"] += 1
                self.schedule(t + self.ttl, "expire_badge", repo)
                self.metrics["badge_peak_total"] = max(self.metrics["badge_peak_total"], sum(self.badges.values()))
                self.metrics["badge_peak_repo"] = max(self.metrics["badge_peak_repo"], self.badges[repo])
        self.metrics["was_hidden"] = not self.visible
        self.update_visibility(repo, t)
        if changed and state != "idle":
            self.signal(repo, t)
        if state in ACTIVE:
            self.schedule(t + self.stale, "stale", (key, revision))
            if self.heartbeat:
                self.schedule(t + self.heartbeat, "heartbeat", (key, revision))

    def run(self, events):
        for t, repo, session, state in events:
            self.schedule(t, "state", (repo, session, state))
        last = 0
        while self.queue:
            t, _, _, kind, data = heapq.heappop(self.queue)
            last = t
            if kind == "state":
                self.report(t, *data)
            elif kind == "expire_badge":
                self.badges[data] -= 1
                self.update_visibility(data, t)
            elif kind == "shrink":
                if data == self.shrink_version and self.expanded:
                    self.metrics["expanded_seconds"] += t - self.expanded_at
                    self.expanded = False
            else:
                key, revision = data
                current = self.sessions.get(key)
                if current is None or current[2] != revision or current[0] not in ACTIVE:
                    continue
                if kind == "heartbeat":
                    self.report(t, *key, current[0], real=False)
                else:
                    if self.desired.get(key) in ACTIVE:
                        self.metrics["false_stale_expiries"] += 1
                    self.active[key[0]] -= 1
                    self.sessions[key] = ("idle", t, revision + 1)
                    self.update_visibility(key[0], t)
        if self.expanded:
            self.metrics["expanded_seconds"] += last - self.expanded_at
        return self.metrics


def self_check():
    assert timestamp("2026-11-29T00:00:00Z") == timestamp(1795910400000)
    duplicate = DockStateStore(8, 30, 0, 120, 30).run([
        (0, 1, 1, "working"), (1, 1, 1, "blocked"), (2, 1, 1, "blocked"),
        (45, 1, 1, "working"), (300, 1, 1, "done")])
    assert duplicate["reminders"] == 2 and duplicate["badge_peak_total"] == 1
    assert duplicate["false_stale_expiries"] == 0
    no_heartbeat = DockStateStore(8, 30, 0, 120, 0).run([(0, 1, 1, "working"), (300, 1, 1, "done")])
    assert no_heartbeat["false_stale_expiries"] == 1
    independent = DockStateStore(8, 30, 0, 120, 0).run([
        (0, 1, 1, "done"), (20, 1, 2, "done"), (40, 1, 3, "done")])
    assert independent["badge_peak_total"] == 2
    assert independent["compact_reopens"] == 2 and independent["hidden_opens"] == 1
    merged = DockStateStore(8, 30, 2, 120, 0).run([(0, 1, 1, "done"), (1, 1, 2, "done")])
    assert merged["reminders"] == 2 and merged["coalesced_visual_signals"] == 1
    raw = [(0, "input", 1, 1, False), (1, "input", 1, 1, True),
           (2, "ask_start", 1, 1, "a"), (3, "ask_start", 1, 1, "b"),
           (4, "ask_end", 1, 1, "a"), (5, "ask_end", 1, 1, "b"),
           (10, "assistant_end", 1, 1, "stop")]
    states, episodes, _ = reconstruct(raw, 0, 20)
    assert len(episodes) == 1 and episodes[0][:2] == (0, 10)
    assert [e[3] for e in states].count("blocked") == 2
    lone_states, _, _ = reconstruct([(0, "input", 1, 1, False)], 0, 20)
    lone = DockStateStore(8, 30, 0, 120, 30).run(lone_states)
    assert lone["false_stale_expiries"] == 0
    assert union_seconds([(0, 10), (5, 15), (20, 22)]) == 17


def build_report(args):
    root = Path.home() / ".omp/agent/sessions"
    end = timestamp(args.as_of) if args.as_of else time.time()
    if end is None:
        raise ValueError("--as-of 必须是 ISO 8601 时间戳")
    cutoff = end - args.days * 86400
    candidates, discovered, mappings = discover(root, cutoff, end, args.files)
    if not candidates:
        raise ValueError("范围内没有可读取的非空 root session JSONL")
    parsed = read_events(candidates, cutoff, end)
    events, activity, counters, types, customs, repos, sources, span, days, generation_durations = parsed
    states, episodes, reconstruction = reconstruct(events, cutoff, end)
    if not states or not span:
        raise ValueError("样本无可回放的结构化状态记录")
    activity = [e for e in activity if cutoff <= e[0] <= end]
    modeled_hours = union_seconds([(e[0], e[1]) for e in episodes]) / 3600
    observed_hours = {width: union_seconds([(t, min(end, t + width)) for t, _, _ in activity]) / 3600
                      for width in (60, 300)}
    active_hours = observed_hours[300]
    points_by_session = defaultdict(list)
    for t, repo, session in sorted(activity):
        points_by_session[(repo, session)].append(t)
    episode_gaps = []
    unsupported_gaps = []
    for start, finish, repo, session, _, _ in episodes:
        points = points_by_session[(repo, session)]
        left = bisect.bisect_left(points, start)
        right = bisect.bisect_right(points, finish)
        boundaries = [start, *points[left:right], finish]
        gaps = [b - a for a, b in zip(boundaries, boundaries[1:])]
        episode_gaps.append(max(gaps))
        unsupported_gaps.extend(gap for gap in gaps if gap > 300)
    if not active_hours:
        raise ValueError("样本无可测量的 active 时间")
    completed = [e[1] - e[0] for e in episodes if not e[4] and not e[5]]
    censored = [e[1] - e[0] for e in episodes if e[4] or e[5]]
    previous = {}
    reminders = []
    for t, repo, session, state in states:
        key = (repo, session)
        if previous.get(key, "idle") != state and state in BADGE:
            reminders.append((t, repo))
        previous[key] = state
    global_gaps = [b[0] - a[0] for a, b in zip(reminders, reminders[1:])]
    by_repo = defaultdict(list)
    for t, repo in reminders:
        by_repo[repo].append(t)
    repo_gaps = [b - a for times in by_repo.values() for a, b in zip(times, times[1:])]
    windows = {width: window_stats(activity, width) for width in (60, 300)}
    no_heartbeat = {stale: DockStateStore(8, 30, 0, stale, 0).run(states) for stale in (90, 120, 180)}
    results = {}
    for parameters in itertools.product((5, 8, 12), (20, 30, 45), (0, 2, 5), (90, 120, 180)):
        results[parameters] = DockStateStore(*parameters, 30).run(states)
    baseline = results[(8, 30, 0, 120)]
    spec = Path(__file__).resolve().parent.parent / "spec.md"
    spec_text = spec.read_text(encoding="utf-8")
    lines = ["# OMP 匿名事件时间线实测与 Floating Dock 回放", "",
        "## 结论与明确参数建议", "",
        "- **保留 shrinkSeconds=8、retentionSeconds=30、heartbeat=30s、staleSessionSeconds=120。** 基线是规格的 38s 独立提醒 TTL。回放只衡量事件密度与状态保留，不能测出人眼舒适度或 Windows 焦点行为；没有足够证据为了降低数字而改变默认值。",
        "- **coalesceSeconds=0 作为状态/红点语义基线。** 规格没有 coalesce 字段或合并规则；2s/5s 仅实验性合并同 repo 的 leading-edge 视觉触发，不删除提醒、不合并 session、不延长旧红点 TTL。优先靠 identical-state 去重与 child 排除控制噪声；不要把实验值误当已核实的生产行为。",
        "- **30s heartbeat 必须与 stale 回收同时落地。** 无心跳时即使持续工作也会失联；有心跳时以下误伤为模型结论，前提是扩展进程和传输能按时运行，不是现场 HTTP 送达测量。", "",
        f"基线：Compact→Expanded **{baseline['compact_reopens']} 次 / {baseline['compact_reopens']/active_hours:.2f} 次每活跃小时**；Hidden→Expanded {baseline['hidden_opens']} 次；最大同时可见 repo {baseline['max_repos']}；红点峰值总数 {baseline['badge_peak_total']} / 单 repo {baseline['badge_peak_repo']}；展开 {baseline['expanded_seconds']/active_hours:.1f} 秒每活跃小时。", "",
        "## 样本范围、隐私与复跑", "",
        f"- 采集边界 UTC：{utc(cutoff)} — {utc(end)}（最近 {args.days} 天）。",
        f"- 窗口内实际记录跨度：{utc(min(span))} — {utc(max(span))}；{len(set(utc(t)[:10] for t in span))} 个有记录日期。",
        f"- 发现非空近期 JSONL {discovered['recent_nonempty_jsonl']}；真实 root session {discovered['root_sessions']}、child session {discovered['child_sessions']}、非 session JSONL {discovered['non_session_jsonl']}。只解析 {len(candidates)} 个按 mtime 等距抽样的 root session 文件，{len(set(s for _, s in sources))} 个 session ID，{len(repos)} 个规范化 header.cwd bucket。",
        f"- 覆盖 repo 数是 **{len(repos)} 个 cwd bucket 的代理值**，不是 Git 根目录审计。没有越界访问 cwd/Git；不同 cwd/subdir/worktree 可能拆成多个 bucket。并行峰值是选中样本的下界，不是全机全集。",
        f"- 主要活跃时长分母：每条真实结构活动之后 5min（截至采集边界）的覆盖区间并集 **{active_hours:.3f} 小时**；重叠不重复累加。",
        f"- 1min 活动覆盖并集 {observed_hours[60]:.3f} 小时；重建 working/blocked 并集 {modeled_hours:.3f} 小时。重建并集跨越未经证实的静默，不是 ground-truth 活跃时间。",
        f"- 时间戳记录 {counters['timestamped_records']:,}；无法解析 JSON 行 {counters['invalid_json_lines']}；非 object 行 {counters['non_object_lines']}；同文件重复 record ID 跳过 {counters['duplicate_record_ids']}。",
        "- 只输出计数、时间、键名和已知枚举；不输出 title、cwd、session ID、提示词、助手正文、工具参数、errorMessage、凭据或文本摘录。脚本在内存中 json.loads 后仅保留结构元数据；不写匿名事件逐条明细。",
        f"- 固定回放边界复跑：`python3 .scratch/floating-dock/probes/replay-sessions.py --as-of {utc(end)} --days {args.days} --files {args.files}`。输入文件若继续追加/修改，mtime 样本仍可能变化；本报告不是不可变快照。默认运行会重写本报告。", "",
        "样本文件按修改日期计数（UTC）：", "", "| 日期 | 文件数 |", "|---|---:|"]
    lines.extend(f"| {day} | {count} |" for day, count in sorted(days.items()))
    lines += ["", "## 已核实 JSONL 结构与生命周期重建", "",
        "- `session` header：`type, id, timestamp, cwd, parentSession, version`。目录是工作目录编码 bucket；header.cwd 是映射依据，不能靠 basename 猜 Git repo。",
        "- `message` record.timestamp 是 ISO 8601；message.timestamp/completedAt 是 epoch milliseconds；assistant.duration 也是 milliseconds。优先使用 completedAt 作助手结束时刻，缺省用 record.timestamp，而不是把生成开始时刻当完成。",
        "- `message.message.role` 为 user / assistant / toolResult 等；assistant.stopReason 有 toolUse / stop / error / aborted。`customType=tool_execution_start` 的 data 包含 toolName/toolCallId/startedAt；对应 toolResult.toolCallId 结束 ask。参数与正文不解析、不输出。",
        f"- root user 消息 {counters['role_user']}，其中 synthetic=true 的注入消息 {counters['synthetic_user_ignored']} 被排除；非 synthetic 输入 {counters['real_user_messages']}。steering 仅刷新现有工作，不切断同一 episode。没有真实 input 的模型启动恢复 {reconstruction['inferred_model_only_starts']} 次。",
        f"- 持久化显式生命周期事件 {counters['explicit_lifecycle_records']}；assistant willContinue/awaitingAsyncWork 字段出现 {counters['lifecycle_flags_present']} 次。**不能直接还原 agent_end 或自动重试的真实意图。**",
        "- 重建规则：非 synthetic user / assistant 生成开始→working；toolUse 不结束；stop→done；aborted/显式 session_exit→idle。error 后若下一条关键事件为同 session 模型开始则视作可恢复并保持 working，否则→error；它只是可检验的结构推断，不宣称等于 OMP auto_retry 事件。",
        "- assistant.stop 后的 async 工作可能暂时标成 done 再 working；此处没有文本/工具参数旁路猜测。实际扩展必须遵从 willContinue/awaitingAsyncWork，以下提醒量与弹开量受此缺失影响。",
        f"- 完整 active episode {len(completed)}；左/右删失 episode {len(censored)}（右删失 {reconstruction['right_censored_episodes']}）。完整分布排除删失；删失只给已观察下界，不把会话最后记录至采集时刻间的静默伪装成持续工作。",
        f"- 超过 300s 的无活动支持间隙 {len(unsupported_gaps)} 个，合计 {sum(unsupported_gaps):.1f}s，最大 {max(unsupported_gaps, default=0):.1f}s；最大间隙超过 300s 的 episode {sum(g > 300 for g in episode_gaps)} 个。这些间隙可能是长时间运行的工具、进程退出或稍后恢复会话；没有生命周期/心跳日志无法区分。300s 仅为报告阈值，不是新状态机设置。",
        "- 回放只输入 root session。状态变化才触发 visual signal；重复 working 心跳刷新 liveness、不展开、不加红点。blocked/done/error 每次 entry 加 1，独立到期 shrink+retention；active 图标即使 badge=0 仍保留，stale 才回收。idle 不触发展开。没有模拟点击、EdgeBar、托盘清空或 maxVisible 截断。", "",
        "目录映射计数：", "", "| 映射形式 | 数量 |", "|---|---:|"]
    lines.extend(f"| {kind} | {count} |" for kind, count in sorted(mappings.items()))
    lines += ["", "## 真实分布（p50 / p90 / p95 / max）", "",
        f"- 直接记录的 assistant 生成时长，秒：{distribution(generation_durations)}；不是端到端 working 生命周期时长。",
        f"- 闭合重建 working/blocked episode 时长（非 ground-truth turn），秒：{distribution(completed)}。episode 不是单次 LLM generation；包含工具等待与重试。即使闭合 episode 也可能跨越未观测间隙。",
        f"- 删失 episode 的已观察时长，秒：{distribution(censored)}。",
        f"- 连续提醒全局间隔，秒：{distribution(global_gaps)}。",
        f"- 连续提醒同 repo 间隔，秒：{distribution(repo_gaps)}。",
        f"- 全局提醒 {len(reminders)} 次 / {len(reminders)/active_hours:.2f} 次每活跃小时；同 repo 提醒间隔 ≤2s {sum(g <= 2 for g in repo_gaps)}、≤5s {sum(g <= 5 for g in repo_gaps)}。", "",
        "滑窗在每个整分钟末取样，以 (t-window,t] 内至少一条 root 结构活动为 active；下面的分钟采样并发分位数仅包含非空窗口，避免夜间零样本掩盖并发。频率分母则使用精确的 5min 覆盖区间并集，不是分钟采样结果；两者都只来自真实结构活动，近期活动不等于真实同时在跑。", ""]
    for width, (parallel, concurrency, all_windows) in windows.items():
        lines += [f"- {width//60}min 并行 repo 数：{distribution(parallel)}；全部窗口 {all_windows}，非空 {len(parallel)}。",
                  f"- {width//60}min 同 repo 并行 session 数（每 repo×非空窗口）：{distribution(concurrency)}。"]
    lines += ["", "### ask、错误与重试", "",
        f"- ask 阻塞调用 {counters['ask_calls']} 次 / {counters['ask_calls']/active_hours:.3f} 次每活跃小时；未配对 ask 结束 {reconstruction['unmatched_ask_ends']}。tool approval / plan review 无显式记录时不能当作 ask=0 的全面证明。",
        f"- assistant error 记录 {counters['assistant_stop_error']}；其中后续模型继续的结构性恢复 {reconstruction['recoverable_assistant_errors']}；retryRecovery 标记 {counters['retry_recovery_messages']}。",
        f"- toolResult.isError=true {counters['tool_result_errors']} / {counters['tool_results']}（{100*counters['tool_result_errors']/max(1,counters['tool_results']):.2f}%）；这些不直接映射 root error 红点。",
        f"- model_usage stopReason=error {counters['model_usage_errors']} / {counters['model_usage_records']}（{100*counters['model_usage_errors']/max(1,counters['model_usage_records']):.2f}%）；涵盖模型调用/辅助调用尝试，不是 auto_retry 次数。",
        "- 真实 auto_retry_start/end 次数不可从不存在的生命周期记录精确估计；上述错误/恢复分别计数，不相加、不从错误字符串推断 429。", "",
        "## staleSessionSeconds：重建长 turn 的候选误伤对比", "",
        "模型把真实输入/模型记录重建为 working 状态上报（输入、模型开始、ask 变化、可恢复错误）刷新失联时钟；普通 toolResult 不自动刷新。无心跳误伤统计是在期望仍 active 时被 stale 过期的次数，不等于全部持续超过阈值的 episode 数。同一 episode 可多次失联再恢复。这些统计相对于重建的 active 状态，并非已证实对实际运行中进程的误判。", "",
        "| stale 秒 | 完整 episode > 阈值 | 删失下界 > 阈值 | 无 heartbeat 候选误伤 | 30s 模拟 heartbeat 误伤 |", "|---:|---:|---:|---:|---:|"]
    for stale in (90, 120, 180):
        lines.append(f"| {stale} | {sum(v>stale for v in completed)} | {sum(v>stale for v in censored)} | {no_heartbeat[stale]['false_stale_expiries']} | {results[(8,30,0,stale)]['false_stale_expiries']} |")
    lines += ["", "120s 可容纳 3 次漏发 30s 心跳后在第 4 个时隙到期；90s/180s 分别是更快/更慢的失联回收。没有现场心跳送达和 scheduler jitter 数据，不能声称 120s 是实测最优。", "",
        "## 参数全因子离散事件回放（81 组）", "",
        "每组使用同一匿名结构流；心跳固定 30s。coalesce 为每 repo 固定 leading-edge 窗口，窗口内只抑制再次重置展开计时；**每条 badge 的数量和 TTL 均保留**。这不是 debounce，不引入延迟。精确 expiry/shrink 与事件同刻时先处理计时器。", "",
        "| shrink | retention | coalesce | stale | Compact 弹开 | 弹开/活跃h | Hidden 打开 | 最大 repo | 红点总峰值 | 单 repo 峰值 | 展开秒/活跃h | 合并视觉信号 | 心跳误伤 |",
        "|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|"]
    for parameters, metric in results.items():
        lines.append("| " + " | ".join(map(str, parameters)) + f" | {metric['compact_reopens']} | {metric['compact_reopens']/active_hours:.2f} | {metric['hidden_opens']} | {metric['max_repos']} | {metric['badge_peak_total']} | {metric['badge_peak_repo']} | {metric['expanded_seconds']/active_hours:.1f} | {metric['coalesced_visual_signals']} | {metric['false_stale_expiries']} |")
    lines += ["", "### 单变量结果与选择依据", ""]
    for name, index, values in (("shrinkSeconds", 0, (5, 8, 12)), ("retentionSeconds", 1, (20, 30, 45)), ("coalesceSeconds", 2, (0, 2, 5)), ("staleSessionSeconds", 3, (90, 120, 180))):
        for value in values:
            parameters = [8, 30, 0, 120]
            parameters[index] = value
            metric = results[tuple(parameters)]
            lines.append(f"- {name}={value}：Compact 弹开 {metric['compact_reopens']/active_hours:.2f}/h，展开 {metric['expanded_seconds']/active_hours:.1f}s/h，最大 repo {metric['max_repos']}，红点总峰值 {metric['badge_peak_total']}。")
    base_reopens = baseline['compact_reopens']
    coalesce_comparison = []
    for value in (0, 2, 5):
        reopens = results[(8, 30, value, 120)]['compact_reopens']
        change = f"{100 * (reopens - base_reopens) / base_reopens:+.1f}%" if base_reopens else "不可估计（基线为零）"
        coalesce_comparison.append(f"{value}s {reopens / active_hours:.2f}/h（相对 0s {change}）")
    def reopen_rate(hours):
        return f"{base_reopens / hours:.2f}/h" if hours else "不可估计（分母为零）"
    lines += ["", f"- coalesce 基线对比：{'；'.join(coalesce_comparison)}。视觉合并不减少 badge；观察到弹开增加时更支持保持 0，不引入合并。",
        f"- 基线 Compact 弹开率的分母敏感性：1min 活动覆盖 {reopen_rate(observed_hours[60])}；5min 活动覆盖 {reopen_rate(observed_hours[300])}；重建并集 {reopen_rate(modeled_hours)}。重建静默未经证实，不能作为唯一活跃小时基线。",
        "- shrink 越长，已展开期间连续信号更容易共享一次展示，但展开面积占用时间通常增加；不以弹开次数单一指标自动选 12。",
        "- retention 延长的是提醒可见尾部，不应延长每个旧提醒寿命；它不控制 active session 保留。未测用户离屏多久，保留 30 是设计默认而非数据证明的必然值。",
        "- 2s/5s 视觉合并不消灭 red dot，并且可能使展开更早收缩、反而提高下一次弹开概率。不存在已验证的合并必要性时不新增行为。",
        "- no-heartbeat 的误伤不能通过把 stale 从 120 简单调到 180 根治；用 periodic 同态刷新解决活性，保留 stale 作为 crash 清理保护。", "",
        "## 证据边界与验证", "",
        f"- 已读取本地 `.scratch/floating-dock/spec.md`：独立 TTL、same-state 去重、root-only badge、blocked 保留、30s heartbeat / 120s stale；该文件包含 coalesceSeconds 字段：{'是' if 'coalesceSeconds' in spec_text else '否'}。",
        "- 验证循环终止条件：独立脚本 assert self-check 通过、真实结构流完成 81 组回放并写出中文统计报告、进程退出码 0；不依赖外部库。",
        "- 已嵌入小型 self-check：时间单位、同态去重、blocked badge 过期但状态保留、30s heartbeat 不误伤、无 heartbeat 误伤、独立 badge TTL、Compact/Hidden 区分、视觉合并不减红点、重叠 ask、steering episode 与单独输入的心跳终止。",
        "- 未运行生产测试、linter、formatter 或 Windows UI。没有读取聊天正文来补齐未持久化生命周期；未测实际传输延迟、窗口焦点、虚拟桌面、DPI/多屏、用户手动收缩。", ""]
    return "\n".join(lines), len(candidates), active_hours, baseline


def main():
    parser = argparse.ArgumentParser(description="匿名化 OMP session 结构统计与 Floating Dock 离散事件回放")
    parser.add_argument("--days", type=int, default=14)
    parser.add_argument("--files", type=int, default=80)
    parser.add_argument("--as-of", help="固定 ISO 8601 采集边界（输入仍是可变文件）")
    args = parser.parse_args()
    if not 7 <= args.days <= 14 or args.files < 2:
        parser.error("--days 必须在 7–14；--files 至少为 2")
    self_check()
    report, count, hours, baseline = build_report(args)
    target = Path(__file__).resolve().with_name("session-baseline.md")
    target.write_text(report, encoding="utf-8")
    print(f"匿名回放完成：{count} 个 root session 文件，{hours:.3f} 活跃小时，81 组参数；基线 Compact 弹开 {baseline['compact_reopens']/hours:.2f}/h。")
    print("报告：.scratch/floating-dock/probes/session-baseline.md；self-check 通过。")


if __name__ == "__main__":
    main()
