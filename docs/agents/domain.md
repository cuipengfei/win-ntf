# Domain docs

本仓库采用 single-context 布局：领域术语位于根目录 `GLOSSARY.md`，架构决策记录位于 `docs/adr/`。

## 阅读规则

探索代码前，读取根目录的 `GLOSSARY.md`，并阅读 `docs/adr/` 中与当前工作相关的 ADR。文件或目录不存在时直接继续；`/domain-modeling` 在术语或决策得到确定时按需创建。

## 使用领域术语

在 issue 标题、重构建议、假设和测试名称中，使用 `GLOSSARY.md` 已定义的术语。需要的概念尚未收录时，检查该概念是否使用了项目已有的名称；存在术语缺口时，记录给 `/domain-modeling`。

## ADR 冲突

提议与现有 ADR 冲突时，明确指出相关 ADR 和重新讨论的理由。
