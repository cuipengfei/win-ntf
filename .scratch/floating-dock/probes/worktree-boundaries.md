# worktree-boundaries — Repo Owner 真实边界实测

- 探测时间：2026-11-29；`git version 2.53.0`；WSL2 Linux。
- 探针：`.scratch/floating-dock/probes/audit-worktrees.py`（只读，exit 0，耗时 0.56s，32 项 self-check 通过）。完整 JSON 输出见探针 stdout（本文件只摘录关键行）。
- 对照实现：`/home/cpf/.omp/agent/extensions/win-ntf-notify.ts:44` 的 `projectFromCwd`（basename 取法，探针内逐字镜像并断言未漂移）。
- 官方依据：git-rev-parse(1)（`--git-common-dir` 显示 `$GIT_COMMON_DIR`，相对路径相对 cwd；`--path-format=absolute` 输出绝对 canonical 路径）、git-worktree(1)（porcelain 第一条记录必为 main worktree；linked worktree 的 `$GIT_COMMON_DIR` 指回主仓 `$GIT_DIR`）。https://git-scm.com/docs/git-rev-parse / https://git-scm.com/docs/git-worktree

## 实测样本统计

| 指标 | 值 |
|---|---|
| `code-inside` 一层目录 | 29 |
| 二层目录（排除 `.git`） | 293 |
| Git 根候选（main + linked） | 24 |
| cwd 样本总数 | 61（Git 48 / 非 Git 13） |
| 按 `--git-common-dir` 归并后的独立 Repo Owner | 23 |
| bare repo | 0（本机扫描范围内未发现） |
| linked worktree 登记数 | 3（在作用域内存活 1，prunable 2） |
| submodule（gitlink） | 0（本机扫描范围内未发现） |
| OMP session 目录 slug | 39（正向匹配 13，不可逆 26） |
| `--git-common-dir` 相对输出 vs `--path-format=absolute` 解析 | 48/48 一致 |

## 真实边界案例

1. **主仓 vs linked worktree 归并（本机唯一实例）**
   - `copilot-api`（main）：`--git-common-dir` → `.git`（相对，需按 cwd 解析）。
   - `copilot-api-cost-view`（linked）：`--git-common-dir` → `/home/cpf/code-inside/copilot-api/.git`（绝对，直接给出）；`--absolute-git-dir` → `…/copilot-api/.git/worktrees/copilot-api-cost-view`。
   - 两者解析后相同 → 同一 Owner `git:/home/cpf/code-inside/copilot-api/.git`，显示名都应为 `copilot-api`。
   - 当前 `projectFromCwd` 会输出两个不同名（`copilot-api` / `copilot-api-cost-view`），把同一仓库拆成两个"项目"。
   - 另有 2 条 prunable 登记（`/tmp/opencode/copilot-api-dev-merge`、`/tmp/replay-old`，目录已不存在）：`worktree list` 仍会列出，不能拿它们的存在性做显示名来源。

2. **仓库深层子目录**
   - `win-ntf/src/WinNtf.Core`：`projectFromCwd` → `WinNtf.Core`（错）；`--git-common-dir` → `../../.git` → 解析为 `/home/cpf/code-inside/win-ntf/.git`；`--show-toplevel` → `/home/cpf/code-inside/win-ntf`；显示名 `win-ntf`。
   - 同类实测：所有仓库子目录（`agc/src`、`copilot-api/src` 等，相对输出为 `../.git`、`../../.git` 不等）都归并回同一 Owner。

3. **非 git 目录 / home 回退**
   - `/home/cpf`：Git exit 128 → 非 Git。basename 会得 `cpf`（把用户名当项目名）；建议回退名 `home`。
   - `/tmp`：非 Git，回退名 `tmp`；`/` → `root`；空/未定义 cwd → `omp`（沿用现有实现的兜底，非空保证成立）。
   - `.omx`、`.opencode` 等非 Git 配置目录：回退名即目录名，非空。

4. **OMP session slug 与 cwd 的对应**
   - slug 只做目录名替换（`/`→`-`，home 相对带前导 `-`），**有损不可逆**：39 个 slug 中 26 个无法反解（`-.omp`、`abs-buntoolbox-<sha>` 等），只作线索不作身份。
   - `-code-inside-copilot-api` 匹配主仓路径；若会话在 linked worktree 里跑，slug 会变成 `-code-inside-copilot-api-cost-view` —— 按 basename/slug 归并把同一 Owner 拆开，按 common dir 归并则正确。
   - `-code-inside-oc` 匹配到非 Git 目录 `/home/cpf/code-inside/oc`（容器目录，内含 3 个独立仓库 `oc/ai`、`oc/opencode`、`oc/oh-my-opencode`）——slug 粒度比仓库粗，仅适合展示提示，不能当 Owner。

5. **裸仓 + worktree / submodule**
   - 本机未发现（0 个）。据官方文档推断（未实测）：bare 下第一条 porcelain 记录带 `bare` 属性、路径即 common dir，显示名取 common dir basename（如 `repo.git`，**不要**猜测性剥 `.git` 后缀）；submodule 的 common dir 为 `<parent>/.git/modules/<name>`，与父仓不同 → 必须独立 Owner。
   - 嵌套独立仓库实测佐证同类边界：`cuipengfei.github.com/.deploy_git`、`hermes/cv`、`oc/*` 都是"目录里另有仓库"，common dir 各不相同，不会被父目录误吞。

6. **路径规范化（末尾斜杠、大小写、Windows/WSL）**
   - 末尾斜杠：`win-ntf///` 规范化后与 `win-ntf` 同 Owner（`posixpath.normpath`）；`projectFromCwd` 的 `/+$` 剥离对 POSIX 足够，但对 `C:\Code\Repo\` 这种反斜杠输入**原样不剥**（实测镜像断言确认）。
   - Windows：`ntpath.normpath` 统一分隔符与末尾斜杠；比较用 `ntpath.normcase`（大小写折叠仅限 Windows 字符串比对）。UNC（`\\Server\Share\Repo`）与 drive（`C:\` → 回退名 `C:`）均有 self-check。
   - POSIX 大小写保留：`/a/Repo` ≠ `/a/repo`（不折叠）。
   - WSL：`\\wsl.localhost\Ubuntu\home\cpf\Repo` 与 `/home/cpf/Repo` 字符串层面无法证明同一仓库；跨视图归并必须以实际文件系统映射为准，**纯字符串规则不做跨系统归并**。
   - 局限：Windows 侧仅为 Python `ntpath` lexical self-check，非 Windows Git 实测。

## 确定性 Repo Owner 解析算法（建议）

```
resolveOwner(cwd):
  1. cwd 为空 → { name: "omp", kind: "unknown" }          # 非空兜底
  2. git -C cwd rev-parse --path-format=absolute --git-common-dir
     失败(≠0) → 非 Git 回退：
       p = normpath(cwd)                    # POSIX 用 posixpath，Windows 用 ntpath；拒绝相对路径
       name = p==home? "home" : basename(p) or splitdrive(p)[0] or "root"
       → { identity: "directory:"+p, name, kind: "non-git" }
  3. common = 输出的绝对路径                              # identity，不用猜后缀
  4. git -C cwd worktree list --porcelain -z
     main = 第一条记录（porcelain 保证 main worktree 在首位；可能带 bare 属性）
  5. name = basename(main.bare ? common : main.path)      # 显示名来自 Git 报告，不剥 .git
     → { identity: "git:"+common, name, kind: "git" }
```

要点：
- **身份与显示名分离**：identity = `git:<common_dir>`（绝对、canonical）；显示名 = main worktree 记录的 basename。linked worktree、仓库任意子目录自动归并。
- 优先 `--path-format=absolute` 直接拿绝对路径，免手工解析相对值（实测 48/48 与"cwd+相对值 resolve"等价）；若需兼容老 Git 再手工 resolve 相对输出。
- `--show-toplevel` 只代表**当前** worktree 根，linked worktree 下会返回自己的路径，不能单独用于归并；仅可作辅助展示。
- `--absolute-git-dir` 在 linked worktree 下指向 `…/.git/worktrees/<id>`（per-worktree），**不是** Owner。
- bare/submodule 由同一规则自然覆盖（步骤 5 的 bare 分支、步骤 3 的 modules 路径），无需特判分支。
- 不读取 `.git` 内部文件、不依赖 `gitdir`/`commondir` 反链（官方明言不要假设文件归属，统一走 rev-parse）。

## 验证边界

- 一手直读：本机 61 个 cwd 样本的 Git 实测（上表）+ 32 项 assert self-check（含 POSIX/Windows normpath、normcase、UNC、home/root/空回退、porcelain 解析、相对路径拒绝）。
- 文档声明：bare repo 与 submodule 行为出自 git-worktree(1)/git-rev-parse(1) 官方文档，本机无样本，未实测。
- 推断（未验证）：Windows/WSL 跨视图路径同一性；Windows Git 实际输出。
- 未读取任何 session 正文；slug 匹配仅限"已存在目录的正向编码"，26 个 unresolved 不猜。
