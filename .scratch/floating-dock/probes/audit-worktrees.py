import json
import ntpath
import os
import posixpath
import re
import subprocess
import time
from collections import Counter, defaultdict
from pathlib import Path


HOME = Path.home()
ROOT = HOME / "code-inside"
SESSIONS = HOME / ".omp/agent/sessions"
EXTENSION = HOME / ".omp/agent/extensions/win-ntf-notify.ts"
ENV = {key: value for key, value in os.environ.items() if not key.startswith("GIT_")}
ENV.update(GIT_OPTIONAL_LOCKS="0", LC_ALL="C")


def git(cwd, *args):
    try:
        result = subprocess.run(
            ["git", "-C", str(cwd), *args], env=ENV,
            capture_output=True, text=True, errors="surrogateescape", timeout=5,
        )
    except (OSError, subprocess.TimeoutExpired) as error:
        return {"exit": None, "error": type(error).__name__}
    if result.returncode:
        # stderr 只用于错误分类，不输出；可能包含用户路径之外的信息。
        kind = "not_git" if "not a git repository" in result.stderr else "git_error"
        return {"exit": result.returncode, "error": kind}
    return {"exit": 0, "value": result.stdout.removesuffix("\n")}


def project_from_cwd(cwd):
    # 逐字对应现有 projectFromCwd 的 / 分割行为，不替它纠正 Windows 路径。
    if not cwd:
        return "omp"
    return re.sub(r"/+$", "", cwd).split("/")[-1] or "omp"


def normalized_path(value, windows=False):
    if not value:
        return None
    module = ntpath if windows else posixpath
    result = module.normpath(value)
    if not module.isabs(result):
        raise ValueError("cwd 必须是绝对路径，不能猜测 drive-relative 或相对目录")
    return result


def fallback_name(value, windows=False):
    normalized = normalized_path(value, windows)
    if normalized is None:
        return "omp"
    if not windows and normalized == str(HOME):
        return "home"
    module = ntpath if windows else posixpath
    return module.basename(normalized) or module.splitdrive(normalized)[0] or "root"


def owner_name(common_dir, main_record):
    # 身份来自 common_dir；显示名来自 Git 报告的 main worktree，不切除猜测的后缀。
    path = common_dir if main_record.get("bare") else main_record["path"]
    return fallback_name(path)


def parse_worktrees(value):
    records = []
    record = {}
    for field in value.split("\0"):
        if not field:
            if record:
                records.append(record)
                record = {}
            continue
        key, _, data = field.partition(" ")
        if key == "worktree":
            record["path"] = data
        elif key in ("bare", "locked", "prunable"):
            record[key] = True
    if record:
        records.append(record)
    return records


def self_check():
    checks = 0

    def equal(actual, expected):
        nonlocal checks
        assert actual == expected, (actual, expected)
        checks += 1

    for value, expected in [(None, "omp"), ("", "omp"), ("/", "omp"),
                            ("///", "omp"), ("/a/repo///", "repo"),
                            ("/a/repo/src/WinNtf.Core", "WinNtf.Core"),
                            ("C:\\Code\\Repo\\", "C:\\Code\\Repo\\")]:
        equal(project_from_cwd(value), expected)
    equal(normalized_path("/a/Repo///"), "/a/Repo")
    equal(normalized_path("/a/repo/../Repo"), "/a/Repo")
    equal(normalized_path("C:\\Code\\Repo\\", True), "C:\\Code\\Repo")
    equal(normalized_path("c:/Code/Repo/", True), "c:\\Code\\Repo")
    equal(normalized_path("\\\\Server\\Share\\Repo\\", True), "\\\\Server\\Share\\Repo")
    equal(ntpath.normcase(normalized_path("C:/Code/Repo/", True)),
          ntpath.normcase(normalized_path("c:/code/repo", True)))
    equal(normalized_path("/a/Repo") != normalized_path("/a/repo"), True)
    equal(normalized_path("\\\\wsl.localhost\\Ubuntu\\home\\cpf\\Repo", True).endswith("Repo"), True)
    for value, windows, expected in [(None, False, "omp"), ("", False, "omp"),
                                     ("/", False, "root"), ("///", False, "root"),
                                     (str(HOME), False, "home"),
                                     ("/tmp/", False, "tmp"),
                                     ("C:\\", True, "C:"),
                                     ("\\\\Server\\Share\\", True, "\\\\Server\\Share"),
                                     ("C:/Code/Repo/", True, "Repo")]:
        equal(fallback_name(value, windows), expected)
    equal(owner_name("/code/repo/.git", {"path": "/code/repo"}), "repo")
    equal(owner_name("/code/repo.git", {"path": "/code/repo.git", "bare": True}), "repo.git")
    equal(owner_name("/code/repo/.git/modules/lib", {"path": "/code/repo/lib"}), "lib")
    equal(owner_name("/code/admin", {"path": "/code/project"}), "project")
    equal(parse_worktrees("worktree /a/repo.git\0bare\0\0worktree /a/foo\nbar\0HEAD private\0prunable private reason\0\0"),
          [{"path": "/a/repo.git", "bare": True}, {"path": "/a/foo\nbar", "prunable": True}])
    for value, windows in [("relative/repo", False), ("C:repo", True), ("\\repo", True)]:
        try:
            normalized_path(value, windows)
        except ValueError:
            checks += 1
        else:
            raise AssertionError("相对路径必须拒绝")
    return checks


def main():
    started = time.monotonic()
    checks = self_check()

    scan_errors = []

    def directories(parent):
        try:
            return sorted((p for p in parent.iterdir() if p.is_dir()), key=str)
        except OSError as error:
            scan_errors.append({"path": str(parent), "error": type(error).__name__})
            return []

    first = directories(ROOT)
    second = [child for parent in first for child in directories(parent) if child.name != ".git"]
    candidates = first + second
    samples = defaultdict(set)
    observations = {}

    def in_scope(path):
        return path.resolve().is_relative_to(ROOT.resolve())

    def add(path, tag):
        samples[str(path)].add(tag)

    def observe(path):
        key = str(path)
        if key in observations:
            return observations[key]
        row = {"cwd": key, "projectFromCwd": project_from_cwd(key), "fallback_name": fallback_name(key)}
        common = git(path, "rev-parse", "--git-common-dir")
        row["common_raw"] = common
        if common["exit"] == 0:
            resolved = str((Path(key) / common["value"]).resolve(strict=True))
            canonical = git(path, "rev-parse", "--path-format=absolute", "--git-common-dir")
            assert canonical["exit"] == 0 and str(Path(canonical["value"]).resolve(strict=True)) == resolved, "common_dir 相对路径解析不一致"
            row.update(common_dir=resolved, common_absolute=canonical,
                       git_dir=git(path, "rev-parse", "--absolute-git-dir"),
                       toplevel=git(path, "rev-parse", "--show-toplevel"),
                       bare=git(path, "rev-parse", "--is-bare-repository"))
        observations[key] = row
        return row

    for path in first:
        add(path, "first_level")
    for path in second:
        if (path / ".git").exists() or ((path / "HEAD").is_file() and (path / "objects").is_dir()):
            add(path, "second_level_git_marker")
    for path in (HOME, Path("/tmp"), ROOT):
        add(path, "non_git_control")
    for path in list(samples):
        observe(path)

    worktree_groups = {}
    submodules = []
    pending = [row for row in observations.values() if "common_dir" in row]
    while pending:
        row = pending.pop(0)
        common_dir = row["common_dir"]
        if common_dir in worktree_groups:
            continue
        listing = git(row["cwd"], "worktree", "list", "--porcelain", "-z")
        assert listing["exit"] == 0, (row["cwd"], listing)
        records = parse_worktrees(listing["value"])
        assert records, "Git 没有报告 main worktree"
        worktree_groups[common_dir] = records
        for number, record in enumerate(records):
            path = Path(record["path"])
            record["exists"] = path.is_dir()
            record["in_scan_scope"] = in_scope(path)
            if not record["exists"] or not record["in_scan_scope"]:
                continue
            add(path, "main_worktree" if number == 0 else "linked_worktree")
            member = observe(path)
            assert member.get("common_dir") == common_dir, "登记 worktree 指向不同 Owner"
            if record.get("bare"):
                continue
            # 从真实目录名选择一层子目录，不读取源码。
            children = directories(path)
            public = [p for p in children if not p.name.startswith(".") and p.name not in ("node_modules", "bin", "obj", "dist", "target")]
            selected = next((p for p in public if p.name == "src"), next(iter(public), None))
            if selected is not None:
                add(selected, "repository_subdirectory")
            stage = git(path, "ls-files", "--stage", "-z")
            assert stage["exit"] == 0, (str(path), stage)
            for entry in stage["value"].split("\0"):
                if not entry.startswith("160000 "):
                    continue
                module = path / entry.partition("\t")[2]
                item = {"parent": str(path), "path": str(module), "exists": module.is_dir()}
                submodules.append(item)
                if item["exists"] and in_scope(module):
                    add(module, "submodule")
                    module_row = observe(module)
                    item["distinct_owner"] = module_row.get("common_dir") not in (None, common_dir)
                    if item["distinct_owner"]:
                        pending.append(module_row)

    core = ROOT / "win-ntf/src/WinNtf.Core"
    if core.is_dir():
        add(core, "requested_deep_subdirectory")
    add(str(ROOT / "win-ntf") + "///", "trailing_slash_control")
    session_rows = []
    # slug 不可逆；只做已存在、限定扫描范围目录的正向编码匹配，不猜未知 cwd。
    slug_candidates = set(candidates) | {Path(path) for path in samples} | {HOME, Path("/tmp"), ROOT}
    for directory in directories(SESSIONS):
        matches = []
        for path in sorted(slug_candidates, key=str):
            forms = {str(path).replace("/", "-")}
            if path.is_relative_to(HOME):
                forms.add("-" + str(path.relative_to(HOME)).replace("/", "-"))
            if directory.name in forms:
                matches.append(str(path))
                add(path, "session_slug_candidate")
        session_rows.append({"slug": directory.name, "matching_existing_paths": matches,
                             "status": "ambiguous" if len(matches) > 1 else "candidate" if matches else "unresolved"})

    for path in sorted(samples):
        row = observe(path)
        row["sources"] = sorted(samples[path])
        if "common_dir" in row:
            records = worktree_groups[row["common_dir"]]
            row["owner_identity"] = "git:" + row["common_dir"]
            row["owner_name"] = owner_name(row["common_dir"], records[0])
        else:
            row["owner_identity"] = "directory:" + str(Path(path).resolve())
            row["owner_name"] = row["fallback_name"]

    grouped = defaultdict(list)
    for row in observations.values():
        if "common_dir" in row:
            grouped[row["common_dir"]].append(row["cwd"])
    linked = [record for records in worktree_groups.values() for record in records[1:]]
    stats = {
        "first_level_directories": len(first), "second_level_directories_excluding_dot_git": len(second),
        "git_root_candidates": sum(("main_worktree" in tags or "linked_worktree" in tags) for tags in samples.values()),
        "cwd_samples": len(observations), "git_cwd_samples": sum("common_dir" in row for row in observations.values()),
        "non_git_cwd_samples": sum("common_dir" not in row for row in observations.values()),
        "distinct_repo_owners": len(grouped), "bare_repo_groups": sum(bool(records[0].get("bare")) for records in worktree_groups.values()),
        "linked_worktree_registrations": len(linked), "existing_linked_worktrees_in_scope": sum(r["exists"] and r["in_scan_scope"] for r in linked),
        "prunable_registrations": sum(bool(r.get("prunable")) for r in linked),
        "submodule_gitlinks": len(submodules), "session_slugs": len(session_rows),
        "session_slug_statuses": dict(Counter(row["status"] for row in session_rows)),
        "self_checks": checks, "scan_errors": len(scan_errors),
    }
    print(json.dumps({
        "说明": "只读结构探测；session 仅目录名；Windows 样本仅 lexical self-check，不是 Windows Git 实测。",
        "git_version": git(ROOT, "--version"), "elapsed_seconds": round(time.monotonic() - started, 3),
        "projectFromCwd_reference": {"path": str(EXTENSION), "exists": EXTENSION.is_file()},
        "statistics": stats, "scan_errors": scan_errors, "samples": sorted(observations.values(), key=lambda row: row["cwd"]),
        "worktree_groups": worktree_groups, "owner_groups": dict(sorted(grouped.items())),
        "submodules": submodules, "session_slugs": session_rows,
    }, ensure_ascii=True, indent=2))


if __name__ == "__main__":
    main()
