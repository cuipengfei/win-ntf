// Seam 3 tests: OMP extension event flow → local HTTP /state payloads.
// Run: bun test examples/omp-extension/win-ntf-notify.test.ts
import { afterAll, afterEach, beforeAll, describe, expect, test } from "bun:test";
import { execSync, spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, rmSync } from "node:fs";
import { homedir, tmpdir } from "node:os";
import { join } from "node:path";
import { createWinNtfTracker, resolveRepoName } from "./win-ntf-notify";

// The test process may itself be spawned from an OMP shell (OMPCODE=1) which
// would mute every event; neutralize the env for the whole file.
const savedOmcode = process.env.OMPCODE;
const savedPort = process.env.WIN_NTF_PORT;
beforeAll(() => {
  delete process.env.OMPCODE;
  delete process.env.WIN_NTF_PORT;
});
afterAll(() => {
  if (savedOmcode !== undefined) process.env.OMPCODE = savedOmcode;
  else delete process.env.OMPCODE;
  if (savedPort !== undefined) process.env.WIN_NTF_PORT = savedPort;
  else delete process.env.WIN_NTF_PORT;
});

// ---------------------------------------------------------------------------
// Git fixtures: main repo + linked worktree + deep subdir + non-git dir.
// ---------------------------------------------------------------------------
let tmpRoot: string;
let mainRepo: string;
let linkedWorktree: string;
let plainDir: string;

beforeAll(() => {
  tmpRoot = mkdtempSync(join(tmpdir(), "winntf-ext-"));
  mainRepo = join(tmpRoot, "alpha-repo");
  mkdirSync(mainRepo);
  execSync("git init -q", { cwd: mainRepo });
  execSync(
    'git -c user.email=t@t -c user.name=t commit -q --allow-empty -m init',
    { cwd: mainRepo },
  );
  execSync("git worktree add -q ../alpha-linked -b wt-branch", { cwd: mainRepo });
  mkdirSync(join(mainRepo, "deep", "nested", "dir"), { recursive: true });
  plainDir = join(tmpRoot, "plain-project");
  mkdirSync(plainDir);
});

afterAll(() => {
  rmSync(tmpRoot, { recursive: true, force: true });
});

// ---------------------------------------------------------------------------
// HTTP stub recording payloads, with optional gate / status.
// ---------------------------------------------------------------------------
interface Stub {
  url: string;
  port: number;
  payloads: Array<Record<string, unknown>>;
  maxConcurrent: number;
  stop(): void;
}

function startStub(opts: { gate?: Promise<void>; status?: number } = {}): Stub {
  const payloads: Array<Record<string, unknown>> = [];
  let concurrent = 0;
  let maxConcurrent = 0;
  const server = Bun.serve({
    port: 0,
    fetch: async (req) => {
      concurrent += 1;
      maxConcurrent = Math.max(maxConcurrent, concurrent);
      if (opts.gate) await opts.gate;
      try {
        payloads.push(await (req.json() as Promise<Record<string, unknown>>));
      } finally {
        concurrent -= 1;
      }
      return new Response(null, { status: opts.status ?? 202 });
    },
  });
  return {
    url: `http://127.0.0.1:${server.port}/state`,
    port: server.port,
    payloads,
    get maxConcurrent() {
      return maxConcurrent;
    },
    stop() {
      server.stop(true);
    },
  };
}

const stubs: Stub[] = [];
afterEach(() => {
  for (const s of stubs) s.stop();
  stubs.length = 0;
});

// ---------------------------------------------------------------------------
// Tracker helpers with injected fake timers.
// ---------------------------------------------------------------------------
interface FakeTimers {
  fn: (() => void) | undefined;
  ms: number | undefined;
  started: number;
  cleared: number;
}

function makeTracker(stub: Stub | undefined, extra: Record<string, unknown> = {}) {
  const timers: FakeTimers = { fn: undefined, ms: undefined, started: 0, cleared: 0 };
  const tracker = createWinNtfTracker({
    url: stub ? stub.url : "http://127.0.0.1:9/state",
    heartbeatMs: 30_000,
    setIntervalFn: (fn: () => void, ms: number) => {
      timers.fn = fn;
      timers.ms = ms;
      timers.started += 1;
      return 1;
    },
    clearIntervalFn: () => {
      timers.cleared += 1;
      timers.fn = undefined;
    },
    nowMs: () => 0,
    ...extra,
  });
  return { tracker, timers };
}

function makeCtx(overrides: Record<string, unknown> = {}) {
  return {
    hasUI: true,
    cwd: plainDir,
    sessionManager: { getSessionId: () => "sess-1" },
    ...overrides,
  };
}

// ---------------------------------------------------------------------------
// resolveRepoName
// ---------------------------------------------------------------------------
describe("resolveRepoName", () => {
  test("main repo, deep subdir and linked worktree merge to the same name", () => {
    expect(resolveRepoName(mainRepo)).toBe("alpha-repo");
    expect(resolveRepoName(join(mainRepo, "deep", "nested", "dir"))).toBe("alpha-repo");
    expect(resolveRepoName(join(tmpRoot, "alpha-linked"))).toBe("alpha-repo");
  });

  test("non-git fallbacks: dir name, home, root, empty", () => {
    expect(resolveRepoName(plainDir)).toBe("plain-project");
    expect(resolveRepoName(homedir(), { runGit: () => undefined })).toBe("home");
    expect(resolveRepoName("/")).toBe("root");
    expect(resolveRepoName("")).toBe("omp");
    expect(resolveRepoName(undefined)).toBe("omp");
  });

  test("bare repo display name keeps .git via common dir", () => {
    const bare = join(tmpRoot, "bare-repo.git");
    mkdirSync(bare);
    execSync("git init -q --bare", { cwd: bare });
    expect(resolveRepoName(bare)).toBe("bare-repo.git");
  });

  test("caches per cwd so git is forked once", () => {
    let calls = 0;
    const cwd = join(tmpRoot, `cache-probe-${Date.now()}`);
    const runGit = () => {
      calls += 1;
      return undefined;
    };
    resolveRepoName(cwd, { runGit });
    resolveRepoName(cwd, { runGit });
    expect(calls).toBe(1);
    expect(resolveRepoName(cwd, { runGit })).toBe(cwd.split("/").pop());
  });
});

// ---------------------------------------------------------------------------
// Event lifecycle mapping
// ---------------------------------------------------------------------------
describe("event lifecycle", () => {
  test("full flow: working/blocked transitions with overlapping waits, monotonic seq", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    const ctx = makeCtx();

    tracker.handle({ type: "session_start" }, ctx);
    tracker.handle({ type: "agent_start" }, ctx);
    tracker.handle({ type: "turn_start", turnIndex: 0, timestamp: 0 }, ctx);
    tracker.handle({ type: "tool_execution_start", toolCallId: "t1", toolName: "ask" }, ctx);
    tracker.handle({ type: "plan_review_requested", reviewId: "r1", sessionId: "sess-1" }, ctx);
    tracker.handle({ type: "plan_review_resolved", reviewId: "r1", sessionId: "sess-1" }, ctx);
    tracker.handle({ type: "tool_execution_end", toolCallId: "t1", toolName: "ask" }, ctx);
    tracker.handle({ type: "tool_approval_requested", sessionId: "sess-1", toolCallId: "t2", toolName: "bash" }, ctx);
    tracker.handle({ type: "tool_approval_resolved", sessionId: "sess-1", toolCallId: "t2", toolName: "bash" }, ctx);
    tracker.handle({ type: "agent_end", messages: [] }, ctx);
    await tracker.flush();

    expect(stub.payloads.map((p) => p.state)).toEqual([
      "idle", // session_start
      "working", // agent_start
      "working", // turn_start
      "blocked", // ask starts (count 1)
      "blocked", // plan review requested (count 2)
      // plan review resolved → count 1, stays blocked, no report
      "working", // ask ends → count 0, active
      "blocked", // approval requested
      "working", // approval resolved
      "done", // agent_end
    ]);
    expect(stub.payloads.map((p) => p.seq)).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9]);
    expect(stub.payloads.every((p) => p.app === "omp" && p.repo === "plain-project")).toBe(true);
    expect(stub.payloads.every((p) => p.sessionId === "sess-1")).toBe(true);
  });

  test("non-ask tool executions are ignored", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    const ctx = makeCtx();
    tracker.handle({ type: "session_start" }, ctx);
    tracker.handle({ type: "agent_start" }, ctx);
    tracker.handle({ type: "tool_execution_start", toolCallId: "b1", toolName: "bash" }, ctx);
    tracker.handle({ type: "tool_execution_end", toolCallId: "b1", toolName: "bash" }, ctx);
    await tracker.flush();
    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working"]);
  });

  test("auto_retry stays working; failure reports error; willContinue keeps working", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    const ctx = makeCtx();
    tracker.handle({ type: "session_start" }, ctx);
    tracker.handle({ type: "agent_start" }, ctx);
    tracker.handle({ type: "auto_retry_start", attempt: 1, maxAttempts: 3, delayMs: 100, errorMessage: "429" }, ctx);
    tracker.handle({ type: "auto_retry_end", success: true, attempt: 1 }, ctx);
    await tracker.flush();
    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working"]);

    tracker.handle({ type: "auto_retry_end", success: false, attempt: 2, finalError: "boom" }, ctx);
    tracker.handle({ type: "agent_end", willContinue: true, messages: [] }, ctx);
    await tracker.flush();
    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working", "error"]);

    // awaitingAsyncWork also keeps the session working (no done yet)
    tracker.handle({ type: "agent_end", awaitingAsyncWork: true, messages: [] }, ctx);
    await tracker.flush();
    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working", "error"]);
  });

  test("agent_end after an error turn reports error, normal reports done", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    const ctx = makeCtx();
    tracker.handle({ type: "session_start" }, ctx);
    tracker.handle({ type: "agent_start" }, ctx);
    tracker.handle(
      { type: "agent_end", messages: [{ role: "assistant", stopReason: "error", errorMessage: "boom" }] },
      ctx,
    );
    tracker.handle({ type: "agent_start" }, ctx);
    tracker.handle({ type: "agent_end", messages: [{ role: "assistant", stopReason: "stop" }] }, ctx);
    await tracker.flush();
    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working", "error", "working", "done"]);
  });

  test("OMPCODE=1 mutes every event", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    const ctx = makeCtx();
    process.env.OMPCODE = "1";
    try {
      tracker.handle({ type: "session_start" }, ctx);
      tracker.handle({ type: "agent_start" }, ctx);
      tracker.handle({ type: "tool_approval_requested", sessionId: "sess-1", toolCallId: "t", toolName: "bash" }, ctx);
      tracker.handle({ type: "agent_end", messages: [] }, ctx);
      await tracker.flush();
      expect(stub.payloads).toEqual([]);
    } finally {
      delete process.env.OMPCODE;
    }
  });

  test("non-UI sessions are muted", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    const ctx = makeCtx({ hasUI: false });
    tracker.handle({ type: "session_start" }, ctx);
    tracker.handle({ type: "agent_start" }, ctx);
    await tracker.flush();
    expect(stub.payloads).toEqual([]);
  });

  test("sessionId falls back to a safe identifier without a session manager", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    tracker.handle({ type: "session_start" }, { hasUI: true, cwd: plainDir });
    tracker.handle({ type: "agent_start" }, { hasUI: true, cwd: plainDir });
    await tracker.flush();
    expect(stub.payloads.length).toBe(2);
    expect(typeof stub.payloads[0].sessionId).toBe("string");
    expect((stub.payloads[0].sessionId as string).length).toBeGreaterThan(0);
  });
});

// ---------------------------------------------------------------------------
// session_switch / session_shutdown
// ---------------------------------------------------------------------------
describe("session boundaries", () => {
  test("session_switch: old closed then new idle, wait counter reset, new session works", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker, timers } = makeTracker(stub);
    const ctx1 = makeCtx();
    const ctx2 = makeCtx({
      sessionManager: { getSessionId: () => "sess-2" },
      cwd: join(tmpRoot, "alpha-linked"),
    });
    tracker.handle({ type: "session_start" }, ctx1);
    tracker.handle({ type: "agent_start" }, ctx1);
    tracker.handle({ type: "tool_approval_requested", sessionId: "sess-1", toolCallId: "t", toolName: "bash" }, ctx1);
    tracker.handle({ type: "session_switch", reason: "new", previousSessionFile: undefined }, ctx2);
    tracker.handle({ type: "agent_start" }, ctx2);
    await tracker.flush();

    expect(stub.payloads.map((p) => [p.sessionId, p.state])).toEqual([
      ["sess-1", "idle"],
      ["sess-1", "working"],
      ["sess-1", "blocked"],
      ["sess-1", "closed"],
      ["sess-2", "idle"],
      ["sess-2", "working"], // proves blockedCount was reset
    ]);
    expect(stub.payloads.map((p) => p.seq)).toEqual([1, 2, 3, 4, 1, 2]);
    expect(stub.payloads[4].repo).toBe("alpha-repo"); // re-resolved for the new cwd
  });

  test("session_branch: old closed then new idle, new session works", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    const ctx1 = makeCtx();
    const ctx2 = makeCtx({
      sessionManager: { getSessionId: () => "sess-2" },
      cwd: join(tmpRoot, "alpha-linked"),
    });
    tracker.handle({ type: "session_start" }, ctx1);
    tracker.handle({ type: "agent_start" }, ctx1);
    tracker.handle({ type: "session_branch" }, ctx2);
    tracker.handle({ type: "agent_start" }, ctx2);
    await tracker.flush();
    expect(stub.payloads.map((p) => [p.sessionId, p.state])).toEqual([
      ["sess-1", "idle"],
      ["sess-1", "working"],
      ["sess-1", "closed"],
      ["sess-2", "idle"],
      ["sess-2", "working"],
    ]);
  });

  test("first event without session_start auto-initializes identity", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    tracker.handle({ type: "agent_start" }, makeCtx());
    await tracker.flush();
    expect(stub.payloads.map((p) => [p.sessionId, p.state])).toEqual([
      ["sess-1", "working"],
    ]);
  });

  test("regular event with a different live sessionId retires the old session", async () => {
    const stub = startStub();
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    const ctx1 = makeCtx();
    const ctx2 = makeCtx({ sessionManager: { getSessionId: () => "sess-2" } });
    tracker.handle({ type: "session_start" }, ctx1);
    tracker.handle({ type: "agent_start" }, ctx1);
    tracker.handle({ type: "agent_start" }, ctx2);
    await tracker.flush();
    expect(stub.payloads.map((p) => [p.sessionId, p.state])).toEqual([
      ["sess-1", "idle"],
      ["sess-1", "working"],
      ["sess-1", "closed"],
      ["sess-2", "idle"],
      ["sess-2", "working"],
    ]);
  });

  test("session_shutdown: closed reported, heartbeat stopped for good", async () => {
    const { promise: gate, resolve: release } = Promise.withResolvers<void>();
    const stub = startStub({ gate });
    stubs.push(stub);
    const { tracker, timers } = makeTracker(stub);
    const ctx = makeCtx();
    tracker.handle({ type: "session_start" }, ctx);
    tracker.handle({ type: "agent_start" }, ctx);
    const completion = tracker.handle({ type: "session_shutdown" }, ctx);
    expect(completion).toBeInstanceOf(Promise);
    release();
    await completion;
    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working", "closed"]);
    expect(timers.cleared).toBeGreaterThanOrEqual(1);
    expect(timers.fn).toBeUndefined(); // closed never heartbeats again
  });
});

// ---------------------------------------------------------------------------
// Sequence numbers across process restarts
// ---------------------------------------------------------------------------
describe("seq across process restarts", () => {
  test("second tracker instance with the same sessionId emits strictly higher seq", async () => {
    const stub = startStub();
    stubs.push(stub);
    const ctx = makeCtx();
    const { tracker: t1 } = makeTracker(stub, { nowMs: () => 1000 });
    t1.handle({ type: "session_start" }, ctx);
    t1.handle({ type: "agent_start" }, ctx);
    t1.handle({ type: "agent_end", messages: [] }, ctx);
    await t1.flush();

    const { tracker: t2 } = makeTracker(stub, { nowMs: () => 2000 });
    t2.handle({ type: "session_start" }, ctx);
    t2.handle({ type: "agent_start" }, ctx);
    await t2.flush();

    const seqs = stub.payloads.map((p) => p.seq as number);
    expect(seqs.length).toBe(5);
    for (let i = 1; i < seqs.length; i += 1) {
      expect(seqs[i]).toBeGreaterThan(seqs[i - 1]);
    }
  });
});

// ---------------------------------------------------------------------------
// Heartbeat
// ---------------------------------------------------------------------------
describe("heartbeat", () => {
  test("heartbeat starts at session_start idle, merges when queued, keeps beating after done", async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => { release = resolve; });
    const stub = startStub({ gate });
    stubs.push(stub);
    const { tracker, timers } = makeTracker(stub);
    const ctx = makeCtx();
    tracker.handle({ type: "session_start" }, ctx);
    tracker.handle({ type: "agent_start" }, ctx);
    expect(timers.ms).toBe(30_000);
    expect(timers.started).toBe(1); // already beating since idle: no restart

    timers.fn!(); // first heartbeat → queued (working request still in flight)
    timers.fn!(); // second heartbeat → merges into the queued heartbeat
    release();
    await tracker.flush();
    expect(stub.payloads.map((p) => [p.state, p.seq])).toEqual([
      ["idle", 1],
      ["working", 2],
      ["working", 3],
    ]);

    tracker.handle({ type: "agent_end", messages: [] }, ctx);
    await tracker.flush();
    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working", "working", "done"]);
    expect(timers.cleared).toBe(0); // done is still open: keep-alive continues
    timers.fn!(); // done heartbeat
    await tracker.flush();
    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working", "working", "done", "done"]);
  });

  test("heartbeat mirrors blocked state", async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => { release = resolve; });
    const stub = startStub({ gate });
    stubs.push(stub);
    const { tracker, timers } = makeTracker(stub);
    const ctx = makeCtx();
    tracker.handle({ type: "session_start" }, ctx);
    tracker.handle({ type: "agent_start" }, ctx);
    tracker.handle({ type: "tool_approval_requested", sessionId: "sess-1", toolCallId: "t", toolName: "bash" }, ctx);
    timers.fn!();
    release();
    await tracker.flush();
    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working", "blocked", "blocked"]);
  });
});

// ---------------------------------------------------------------------------
// FIFO single-flight queue under delayed responses
// ---------------------------------------------------------------------------
describe("outbound queue", () => {
  test("delayed server keeps FIFO order, monotonic seq, single flight", async () => {
    let release!: () => void;
    const gate = new Promise<void>((resolve) => { release = resolve; });
    const stub = startStub({ gate });
    stubs.push(stub);
    const { tracker } = makeTracker(stub);
    const ctx = makeCtx();
    tracker.handle({ type: "session_start" }, ctx);
    tracker.handle({ type: "agent_start" }, ctx);
    tracker.handle({ type: "tool_execution_start", toolCallId: "t1", toolName: "ask" }, ctx);
    tracker.handle({ type: "tool_execution_end", toolCallId: "t1", toolName: "ask" }, ctx);
    tracker.handle({ type: "agent_end", messages: [] }, ctx);
    release();
    await tracker.flush();

    expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working", "blocked", "working", "done"]);
    expect(stub.payloads.map((p) => p.seq)).toEqual([1, 2, 3, 4, 5]);
    expect(stub.maxConcurrent).toBe(1);
  });

  test("offline host: one-line warn per post, never throws, queue drains", async () => {
    const { tracker } = makeTracker(undefined, { fetchFn: async () => { throw new TypeError("fetch failed"); } });
    const warns: string[] = [];
    const originalWarn = console.warn;
    console.warn = (msg?: unknown) => { warns.push(String(msg)); };
    try {
      const ctx = makeCtx();
      tracker.handle({ type: "session_start" }, ctx);
      tracker.handle({ type: "agent_start" }, ctx);
      tracker.handle({ type: "agent_end", messages: [] }, ctx);
      await tracker.flush(); // must not reject or hang
    } finally {
      console.warn = originalWarn;
    }
    expect(warns.length).toBe(3);
    for (const w of warns) {
      expect(w).toContain("http://127.0.0.1:9/state");
      expect(w.split("\n").length).toBe(1);
    }
  });

  test("non-2xx responses warn once per post with URL and status, never throw", async () => {
    const stub = startStub({ status: 500 });
    stubs.push(stub);
    const warns: string[] = [];
    const originalWarn = console.warn;
    console.warn = (msg?: unknown) => { warns.push(String(msg)); };
    try {
      const { tracker } = makeTracker(stub);
      const ctx = makeCtx();
      tracker.handle({ type: "session_start" }, ctx);
      tracker.handle({ type: "agent_start" }, ctx);
      tracker.handle({ type: "agent_end", messages: [] }, ctx);
      await tracker.flush(); // must not reject
    } finally {
      console.warn = originalWarn;
    }
    expect(stub.payloads.length).toBe(3);
    expect(warns.length).toBe(3);
    for (const w of warns) {
      expect(w).toContain(stub.url);
      expect(w).toContain("500");
      expect(w.split("\n").length).toBe(1);
    }
  });

  test("default URL honors WIN_NTF_PORT", async () => {
    const stub = startStub();
    stubs.push(stub);
    process.env.WIN_NTF_PORT = String(stub.port);
    try {
      const timers: FakeTimers = { fn: undefined, ms: undefined, started: 0, cleared: 0 };
      const tracker = createWinNtfTracker({
        setIntervalFn: (fn: () => void, ms: number) => {
          timers.fn = fn;
          return 1;
        },
        clearIntervalFn: () => {},
      });
      tracker.handle({ type: "session_start" }, makeCtx());
      tracker.handle({ type: "agent_start" }, makeCtx());
      await tracker.flush();
      expect(stub.payloads.map((p) => p.state)).toEqual(["idle", "working"]);
    } finally {
      delete process.env.WIN_NTF_PORT;
    }
  });
});
