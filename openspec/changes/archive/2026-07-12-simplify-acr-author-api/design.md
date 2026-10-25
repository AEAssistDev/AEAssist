## Context

当前 package rotation 同时是状态对象、能力清单和 callback 接口实现。默认接口成员减轻了当下的源码修改，却仍让每个新增能力进入公共接口，并把未发布能力注册成 no-op callback。`Authoring*` 又同时指 UI 声明、设置值、持久化和 callback 快照，作者无法从名称判断用途。

## Goals / Non-Goals

**Goals:**
- 让最小 ACR 只提供 resolver，其他能力通过 `return Rotation.Create(...).Ui(...).Plans(...)` 按需组合。
- 让作者 API 使用短且贴近用途的 rotation、UI、control、setting、binding 术语。
- 加载期冻结、深拷贝、校验全部声明，只为已发布能力注册 callback。
- 保持 session revoke、drain、dispose、ALC unload 顺序及每帧零能力发现开销。

**Non-Goals:**
- 不兼容 ABI 2 package，不提供适配器或旧类型别名。
- 不重命名所有内部领域词；`CombatFrame`、resolver、Plan、attempt、timeline 等已有明确含义的名称保持不变。
- 不开放任意 UI renderer、宿主服务或通用动作提交能力。

## Decisions

### 1. 入口返回 sealed fluent `Rotation`

`IRoutinePackage.CreateRotation` 直接返回 Contracts 所有的 sealed `Rotation`。`Rotation.Create(resolvers, callback)` 要求 resolver；`Ui`、`Plans`、`PlanBindings`、`Commands`、`Timeline`、`Lifecycle`、`Events` 和 `OnDispose` 均返回自身并且最多设置一次。

不保留 package 实现接口。具体类新增方法对旧调用方二进制兼容，未来新增可选能力只增加 fluent 方法，不要求现有 ACR 状态类修改。相比“最小接口 + builder”，单一对象避免双轨 API 和不必要的作者概念。

### 2. 普通状态对象提供 method group

ACR 自己的 `BardRotation` 等类型只是普通状态对象，其方法作为 delegate 传给 fluent API。静态 Plan 只发布定义，不要求 dummy callback；动态 Plan 可使用带 callback 的重载。生命周期和清理均为显式 opt-in。

### 3. 明确而有限的命名收敛

作者 ABI 使用 `IRoutinePackage`、`RotationInfo`、`Rotation`、`RotationUi`、`UiControl`、`SettingValue`、`SettingsSnapshot`、`Binding`、`Command` 和 `PlanBinding`。Core 对应服务使用 `RotationUiService`/`RotationUiSession`，宿主适配接口改为 internal `IRotationRuntime`。

本次不机械删除所有 `Definition`/`Registration` 后缀，只修改作者频繁接触且职责明确的类型，避免把一次 API 修复扩大成无边界词汇替换。

### 4. 冻结视图仅供宿主使用

Contracts 通过 `InternalsVisibleTo("AEAssist4")` 暴露 internal freeze 结果。冻结时数组化并校验所有集合、绑定引用、枚举和值范围；冻结后 fluent mutation 抛出异常。Core 将 callback ID 存为必需 resolver 字段和 nullable 可选字段，不使用每帧字典或反射扫描。

### 5. delegate 与 ALC 所有权

Contracts `Rotation` 来自 Default ALC，因此不再要求返回对象类型属于 package assembly。宿主改为验证非静态 delegate target 位于 candidate ALC（允许 package 私有依赖程序集）。关闭时先 revoke/drain，再投递 Exit，随后移除 registry cell、清空 frozen/fluent delegate、逐项执行清理并卸载 ALC。

### 6. ABI 递增

Contracts ABI 提升到 3.0。当前项目未正式稳定发布，不添加旧接口、旧名称或转发成员。后续新增纯可选 fluent 能力递增 minor；修改必需 resolver 或既有语义才递增 major。

## Risks / Trade-offs

- [大范围源码重命名遗漏] → 使用全仓搜索、ABI 反射测试、Demo production E2E 和完整构建验证。
- [fluent 对象来自 Default ALC，弱化旧类型来源检查] → 校验所有 package delegate target 的实际 ALC，而不是容器对象程序集。
- [不可变 binding 长期持有 package delegate] → binding 可主动清空 callback，且必须在 `Unload` 前完成。
- [过度简化名称产生歧义] → 只简化作者边界和直接对应 Core 类型，保留成熟领域词及版本后缀。
- [链式配置重复覆盖难以发现] → 每个单值能力只允许设置一次，重复调用在 candidate preparation 阶段失败。

## Migration Plan

1. 建立 ABI 3 Contracts 名称和 fluent rotation，并增加契约形状测试。
2. 修改 loader、registry、proxy 和 Core UI/settings 名称，保持关闭事务顺序。
3. 迁移 Demo、fixtures、E2E、基准与文档。
4. 执行 focused tests、Release solution build、strict OpenSpec validation 和 ALC 回收测试。

## Open Questions

无。ABI 尚未稳定发布，采用直接破坏性迁移。
