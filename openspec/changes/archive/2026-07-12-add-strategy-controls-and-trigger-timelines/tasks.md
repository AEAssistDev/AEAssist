## 1. StrategyControl 与授权

- [x] 1.1 实现六类封闭 payload；Plan 仅支持 `Allow|Hold`，不得创建 plan。
- [x] 1.2 实现固定大小 host token，并在 publication、prepare、commit 和 actual action 前校验。
- [x] 1.3 实现确定性的 control 替换、合并、snapshot 与单调 consumption。

## 2. Trigger 与 activation

- [x] 2.1 实现封闭 condition AST，并只读取当前 frame 与其中的 `CombatEventBatch`。
- [x] 2.2 实现 `OnRise|WhileTrue|OnEvent` 与 `OncePerScope|Cooldown`。
- [x] 2.3 实现简化 scope 生命周期和 pause/stop 不重放语义。
- [x] 2.4 实现四类 trigger action，以及完整 candidate 的原子发布。

## 3. Timeline variables

- [x] 3.1 实现不含 `Bytes` 的 value union，并禁止持久化 `Entity`。
- [x] 3.2 实现 `timeline-variables.json` 的纯函数迁移、保存和 main/bak/default 恢复。
- [x] 3.3 保持 timeline 数据 ownership 独立，并允许底层接入共享 `AtomicJsonStore`。

## 4. 集成与验证

- [x] 4.1 集成 execution 唯一全序、runtime snapshot 和 diagnostics partition。
- [x] 4.2 添加 trigger、授权、变量、pause/stop、热重载和 ALC 回收测试。
- [x] 4.3 运行当前相关 tests、`dotnet build AEAssist4.sln` 和 strict validate。
