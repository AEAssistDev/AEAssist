# 文档规则

本文规定仓库文档的结构、内容与维护方式；行为契约在 `openspec/specs/`。

## 目录文档覆盖范围

`AGENTS.md` 仅置于需要跨目录导航或承载非显然约定的目录：

- 工程根（构建入口、依赖边界、加载方式）；
- Core 的框架机制层与主要业务子系统；
- 测试与工具工程根。

子目录不单独建文档：单文件类型、纯值类型、测试夹具、工具子命令由最近祖先的 `AGENTS.md`、代码地图（`mcp__codemap__codemap`，静态总览 `.dsh/codemap/CODE_MAP.md`）与代码注释覆盖。

每份 `AGENTS.md` 必须列出直属子目录及一行职责，使任意源码目录均可从最近带文档祖先导航到。

## `AGENTS.md` 内容限定

只写四类内容：

1. 本目录直属 `.cs` 文件声明的顶层类型名（不含更深层子目录）及直属子目录一行职责表。
2. 本地约定与失败模式：顺序、线程、ABI、静默失败、生成器与分析器约束。
3. 本目录验证命令。
4. 与代码行为有关的事实，附 `文件:行号`（目录职责、命名空间、编码约定等不指向具体行号的陈述除外）。

## 只写现状

文档只描述当前代码：

- 用现在时陈述事实；不写变更叙事、变更动机、方案对比、执行过程、里程碑、进度、待办或主观评价。
- 不保留已完成的计划或设计稿，有效结论直接并入现行参考文档。
- 外部事实（游戏版本、API 行为）注明适用版本。
- 文档与代码冲突时以代码为准，修正文档。

## 文档分类

| 内容 | 位置 |
|---|---|
| 可写成 WHEN/THEN 的行为契约 | `openspec/specs/<capability>/spec.md` |
| 跨领域的现行参考（架构、契约、格式、发布基线、性能） | `docs/`（ACR 侧在 `acr/docs/`） |
| 目录导航与本地约定 | 最近祖先目录的 `AGENTS.md` |

`docs/` 只放现行参考；不设 `plans/`、`archive/`、`history/`、`design/` 子目录。

## 同步与体积预算

目录结构、公开接口或本地约定变化时，同步更新受影响的 `AGENTS.md`；纯实现改动不要求。

单份 `AGENTS.md` 体积上限 **8.5 KB**，单条祖先到叶子的目录链总预算 **35 KB**。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File docs/conventions/check-agents-chains.ps1
dotnet test test/AEAssist4.CombatRoutine.Tests -c Debug -p:Platform=x64
```
