## Context

CombatRoutine 当前已经具备基础 Slot 调度器、外部 ACR 加载、Rotation 生命周期、统一 `TargetType`/`ActionTarget` 模型和 Demo Bard ACR。现状的主要问题是运行时闭环仍不完整：用户可以构建 Demo ACR，但还不能稳定地在 UI 中完成 reload、选择 current rotation、观察 resolver/sequence/action 行为并验证常用动作路径。

旧版 AEAssist CombatRoutine 的迁移面很大，包括 `BattleData`、Target selector、QT/Hotkey、Potion、Countdown、Setting UI、Trigger line、Overlay、Cloud ACR、DataCenter 等。直接整体迁移会把架构、UI、配置、时间轴和网络能力混在一起，难以 review。本阶段只推进 runtime usability：让最小 ACR 可以被选择、运行、观察和通过常用动作入口验证。

## Goals / Non-Goals

**Goals:**

- 提供 CombatRoutine UI 的运行时闭环：reload all、选择 current rotation、显示当前状态和加载结果。
- 补齐 `ActionTarget` 到真实执行路径的关键行为：target target、小队成员、指定 entity id、动态目标、地点目标。
- 提供最小目标选择服务，让 ACR 在无目标或目标不可用时能请求一个可用目标。
- 提供 utility action API：Sprint、Potion、Item、倒计时预插入、hotkey/queue action。
- 让 Demo Bard 覆盖 GCD、oGCD、sequence、utility action 和 runtime UI 验证路径。
- 保持 Simulator 可通过 Mock MemApi 覆盖运行时验证。

**Non-Goals:**

- 不迁移旧版完整 Trigger line 系统。
- 不迁移旧版 Cloud ACR、在线资源更新和自动时间轴更新。
- 不迁移旧版完整 Overlay、QT 编辑器和所有 setting tab。
- 不实现生产级 Bard 逻辑或完整职业 ACR。
- 不在 CombatRoutine 或外部 ACR 中直接调用 FFXIVClientStructs。

## Decisions

1. 先做 runtime control，而不是完整配置系统。

   本阶段 UI 只保留运行时必要操作：reload、select、enabled/pause/stop、当前 rotation、加载记录、调度状态。持久化 rotation 选择和完整 ACR setting UI 后续单独提 change。

   备选方案是直接迁移旧版 `ViewSettingManager`、JobView、QT 和 hotkey UI。该方案不采用，因为会引入大量 UI 状态、配置持久化和旧版交互模式，超过本阶段目标。

2. 目标选择作为 CombatRoutine 顶层服务，底层查询仍通过 MemApi。

   新增最小 `ITargetSelectionService` 一类的服务，负责从 `IMemApiTarget`、`IMemApiClient`、`IMemApiParty` 等接口组合出“当前可用战斗目标”。服务只返回统一目标数据或 `ActionTarget`，不暴露 Dalamud/FCS 指针。

   备选方案是把目标选择直接塞进 `MemApiAction.ResolveTarget`。该方案不采用，因为目标选择是业务策略，MemApiAction 应只负责把明确 target payload 解析成游戏动作调用。

3. utility action 走 `ICombatRoutineService` API 入队，不让 UI 或 ACR 直接改 scheduler。

   Sprint、Potion、Item、Countdown、Hotkey queue 都通过公开 service 方法构建 `Slot` 或 `SlotAction`。scheduler 仍独占队列状态，UI 和 ACR 不直接操作内部队列。

   备选方案是让 Demo ACR 或 UI 自行 new slot 并调用多个底层队列方法。该方案不采用，因为会把 action category、TTL、retry、source name 等策略复制到调用点。

4. 地点目标先实现可观察降级，再补真实地面技能释放。

   如果当前 Dalamud/FCS 方法签名不能稳定支持地面放置，本阶段至少让 `ActionTarget.Location` 在 MemApi 中有明确失败原因并不误打到默认目标。真实地点释放可作为本 change 内任务，如果 API 可确认则实现；否则保留为显式 unsupported 状态。

   备选方案是直接猜测底层 `UseAction` 参数。该方案不采用，因为误释放地面技能风险高。

5. Demo Bard 只作为 API 示例，不作为战斗逻辑质量目标。

   Demo Bard 覆盖 GCD、oGCD、sequence、potion/hotkey 示例和 reload/select 验证即可。其动作选择可以简单，但必须能体现 API 使用方式。

## Risks / Trade-offs

- 旧版迁移范围继续膨胀 → 通过 Non-Goals 明确排除 Trigger/Cloud/Overlay/完整 QT。
- `ActionTarget.Location` 底层能力不确定 → 先实现明确失败/诊断，确认 API 后再实现真实地点释放。
- UI runtime 操作与 scheduler 状态竞争 → 所有修改仍通过 `ICombatRoutineService` 和 `RotationManager` 加锁/清理路径。
- Target selection 容易变成旧版完整目标选择器 → 本阶段只实现最小可用目标查询和一两个策略，不迁移复杂筛选 UI。
- Demo Bard 行为可能看起来“不聪明” → 明确 Demo 是 API 验证样例，不代表职业 ACR 质量。

## Migration Plan

1. 先补 runtime UI 和 RotationManager selection/reload 可观察性，完成归档遗留 `11.4` 验证。
2. 补 `ActionTarget` 真实解析和失败诊断，保持旧 API 构造方式仍可编译。
3. 增加目标选择服务和最小目标策略，接入 context/snapshot。
4. 增加 utility action service API，统一 Sprint、Potion、Item、Countdown、Hotkey queue 入口。
5. 扩展 Demo Bard 示例并用 Simulator/Core/Demo ACR 构建验证。
