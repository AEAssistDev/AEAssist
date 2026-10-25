## 1. `module-documentation`：门槛降级

- [x] 1.1 delta：`RENAMED` + `MODIFIED` 第一条 Requirement——义务改成"每个含源码目录都要在某份 `AGENTS.md` 里有一节、点名顶层类型"，体量降级为经验判据。
- [x] 1.2 两个 scenario 换成仓库里的两个真实方向：只由祖先一节覆盖（`ACR.Demo/Bard`）、小目录单独成篇（`Framework/Lifecycle`）。
- [x] 1.3 主规格的 `## Purpose` 里"存在门槛"的措辞对齐（`openspec` 的归档只替换 Requirement 块，Purpose 不在其中，直接改）。

## 2. `combat-routine-package-demo`：`Kit/` 校验命令限定源码

- [x] 2.1 delta：`MODIFIED` `Demo 区分通用声明机器与职业业务`，`grep -rn "Bard[A-Za-z]" .../Kit/` 加 `--include=*.cs`；五个 scenario 全数保留。

## 3. 对齐复述了旧门槛的文档

- [x] 3.1 根 `AGENTS.md` 第 1 条：改成"每个含源码目录都要在某份 `AGENTS.md` 里被描述到"，体量写成经验判据。
- [x] 3.2 `Modules/CombatRoutine/AGENTS.md`：`Hosting/`、`Hotkeys/`、`Strategy/` 三处"未达门槛"的措辞去掉门槛口径——`Strategy/` 按旧规则本来就是**达标**的（单文件 599 行），那句一直是错的。
- [x] 3.3 确认 `Framework/Lifecycle` 这类小目录**不合并**：它的内容（每帧管线机制）是实质说明而非转发父级。

## 4. 验证

- [x] 4.1 `openspec validate 2026-09-25-align-doc-rules-with-repo --strict` 通过。
- [x] 4.2 归档后 `openspec validate --all --strict` 全绿。
- [x] 4.3 按新规则的义务重数一遍仓库：每个含源码目录都能在某份 `AGENTS.md` 里找到自己的一节。
