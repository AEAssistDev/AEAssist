## MODIFIED Requirements

### Requirement: Demo 区分通用声明机器与职业业务
Demo 的源码 SHALL 分两层组织：`Kit/` 放与职业无关的声明机器，`Bard/` 放诗人业务。**分界是硬性的：`Kit/` 内的源码 SHALL NOT 出现任何 `Bard` 标识符引用**（注释里举例不受此限）。判据是"能不能原样搬给另一个职业用"——拿不准就留 `Bard/`，`Kit/` 只收确凿无争议的，不为了对称往里塞。

`Kit/` SHALL 容纳：Always lane 的帧级守卫、序列 → `PlanDefinition` 的构建与推进、`ActionCatalogEntry` 的构造工厂、以及控件 / named mutation / priority request 模板 / 热键四类声明 builder。`Bard/` SHALL 保留：动作与状态 id 目录、规则表读法（含爆发档位门控）、爆发窗口与保留清单、AoE 形状常量与工厂、歌曲映射、状态与生命周期回调、各 lane 规则表。

`Kit/` 的名字 SHALL NOT 用 `Authoring`：仓内 `AEAssist4.CombatRoutine.Contracts/Authoring/` 与 `AEAssist4/Modules/CombatRoutine/Authoring/` 已占用该词且含义相反（宿主给作者的表面 vs 包内私有工具），三者同名不同义。

`Kit/` 类型 SHALL 为 `internal`，命名空间 SHALL 为 `AEAssist.ACR.Demo.Kit`。

搬移 SHALL 是行为中性的：resolver 注册键与顺序、plan 步骤键编号、诊断键、catalog 内容、`RotationUi` 声明、resolver 决策结果 SHALL 全部不变，且测试源码 SHALL NOT 因此改动。

#### Scenario: 通用机器与业务分界可见
- **WHEN** 一个作者打开 Demo 源码想知道"哪部分我可以照抄给别的职业"
- **THEN** 他看 `Kit/` 目录即可，且 `Kit/` 内不出现任何 `Bard` 标识符

#### Scenario: 通用机器不引用职业符号
- **WHEN** 用 `grep -rn "Bard[A-Za-z]" src/AEAssist.ACR.Demo/Kit/ --include=*.cs` 检查
- **THEN** 零命中。（命令必须限定到源码：`Kit/AGENTS.md` 自己就在这个目录里，正文拿 `BardBurst` 当反例举过，不限定会命中它。）

#### Scenario: 带职业概念的东西不被搬进通用层
- **WHEN** 检查爆发档位（`BurstTier`/`BardBurst`）、保留清单（`BardReserve`）、规则表读法（`BardRule`）、AoE 形状常量（`BardAoeShapes`）
- **THEN** 它们全部留在 `Bard/`，`Kit/` 里没有它们的替代物或转发外壳

#### Scenario: 搬移不改行为
- **WHEN** 搬移完成后跑全量测试
- **THEN** 全部通过且测试源码没有任何改动

#### Scenario: 声明 builder 不靠位置实参重建值
- **WHEN** 检查 `Kit/UiControls` 与 `Kit/RotationHotkeys` 里挂条件后再构造契约记录的代码
- **THEN** 它使用命名实参（契约记录以后新增字段时不会静默错位），且发生在 `Build()` 时而非每次挂条件时
