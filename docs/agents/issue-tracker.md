# Issue tracker：本地 Markdown

本仓库的 issues 和 specs 以 Markdown 文件保存在 `.scratch/` 下。

## 约定

- 每个功能使用一个目录：`.scratch/<feature-slug>/`。
- Spec 位于 `.scratch/<feature-slug>/spec.md`。
- 每个 implementation issue 单独存放在 `.scratch/<feature-slug>/issues/<NN>-<slug>.md`，从 `01` 开始编号。
- 在 issue 文件顶部附近的 `Status:` 行记录 triage 状态；状态名称见 `triage-labels.md`。
- 评论和对话记录追加到文件末尾的 `## Comments` 下。

## 发布和读取

技能要求发布到 issue tracker 时，在 `.scratch/<feature-slug>/` 下创建对应文件和所需目录。技能要求读取 ticket 时，读取用户指定的文件；用户提供编号时，根据所属功能定位文件。

## Wayfinding

- Map：`.scratch/<effort>/map.md`，记录 Notes、Decisions-so-far 和 Fog。
- Child ticket：`.scratch/<effort>/issues/NN-<slug>.md`，从 `01` 开始编号，正文记录问题；`Type:` 记录 `research`、`prototype`、`grilling` 或 `task`，`Status:` 记录 `claimed` 或 `resolved`。
- Blocking：在文件顶部附近使用 `Blocked by: NN, NN`。列出的 ticket 全部为 `resolved` 时，该 ticket 解除阻塞。
- Frontier：筛选开放、没有未解决阻塞项且尚未认领的 ticket，按编号选择第一个。
- Claim：开始工作前写入并保存 `Status: claimed`。
- Resolve：在 `## Answer` 下追加答案，将 `Status:` 设为 `resolved`，并在 map 的 Decisions-so-far 中追加摘要和链接。
