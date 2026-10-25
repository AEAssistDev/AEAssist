## MODIFIED Requirements

### Requirement: 形状判定用形状值而不是圆形近似
Contracts SHALL 在 `Geometry/` 下提供一组"冻结在世界空间"的形状值类型（`AoeCircle`/`AoeDonut`/`AoeCone`/`AoeDonutSector`/`AoeRect`/`AoeCross`/`AoeCapsule`），每个形状自带原点与朝向，且 SHALL 只实现一个到边界的有符号距离 `Distance(Vector3)`（负值在形状内部，参数非法或点非有限时返回 NaN）。其余语义 SHALL 由 `AoeShapeExtensions` 的泛型扩展对全族只声明一次：`Contains<TShape>(TShape, Vector3)`、`Contains<TShape>(TShape, in EntitySnapshot)`、`TryDistance<TShape>(TShape, in EntitySnapshot, out float)`，并满足 `Contains(p) ⟺ Distance(p) <= 0`。形状的半径 SHALL 从形状自身原点算起，不含被判定实体以外的 hitbox。朝向 SHALL 用游戏约定（朝向 `f` 对应方向 `(sin f, 0, cos f)`，即 `Atan2(d.X, d.Z)`），与 `EntitySnapshot.FacingRadians` 直接兼容。判定 SHALL NOT 分配：泛型参数 SHALL 约束为 `struct, IAoeShape`，实现 SHALL NOT 引入每帧闭包、`params` 或接口装箱。矩形/十字一类由半平面取 max 组合出来的形状，其**外部距离**在拐角区域 SHALL 被文档标记为保守下界，不得对外宣称是精确 SDF。**形状 SHALL 按技能声明，SHALL NOT 按职业或全局共用一组参数**：同一职业的不同 AoE 技能形状不同（锥形、目标中心圆、直线矩形），拿一个形状套所有技能既会把打不到的单位算进来，也会漏掉打得到的。调用方可空地传入形状以表达"这次判不了"（读不到位置等），此时 SHALL 退回保守结论而不是猜一个形状。

#### Scenario: 作者判断这一发 AoE 的收益
- **WHEN** 作者要判断"现在放这发锥形 AoE 能打到几个敌人"
- **THEN** 他构造一个带原点与朝向的 `AoeCone` 并调用 `FrameQuery.CountHostileHits(frame, cone)`，得到按真实形状（含实体 hitbox，相切算命中）统计的敌对数量，而不是拿"目标周围多大范围"的圆形近似去数

#### Scenario: 形状参数非法
- **WHEN** 形状以负半径、非有限朝向或越界半角构造
- **THEN** `Distance` 返回 NaN、`Contains` 恒为 false，不拿非法参数编一个"命中"出来

#### Scenario: 实体位置或 hitbox 读不到
- **WHEN** 被判定的实体没有位置或没有 hitbox 半径
- **THEN** `Contains` 与 `TryDistance` 都返回 false，该实体不计入命中数，而不是被当成零半径实体混进计数

#### Scenario: 路径面积为零的判定不进热路径
- **WHEN** benchmark 在容量稳定后测量 AoE geometry profile
- **THEN** 每个实体一次的 `Contains` 判定为 `0 B` 托管分配

#### Scenario: 同一职业的两个 AoE 技能形状不同
- **WHEN** 一堆敌人聚在目标周围、却全部落在玩家背后
- **THEN** 按"目标中心圆"判定的技能把它们计入命中并判成 AoE，而按"玩家面前锥形"判定的技能不计入并退回单体

#### Scenario: 形状所需的位置读不到
- **WHEN** 判定所需的位置（比如目标位置）读不到，调用方传入了空形状
- **THEN** 判定退回保守结论（单体），而不是用一个缺参数的形状继续算
