# 绘灵法师 PvE ACR

`PictomancerAI` 的旋转标识为 `AEAssist.ACR.PictomancerAI::ai.pct`，按有效等级覆盖 1–100 级。将 `Output/<配置>/ACR/PictomancerAI/` 整个目录交给 AEAssist4，宿主扫描后按职业选择。设置中的「倒计时预读彩虹点滴」默认启用。

- 脱战时可在无目标的情况下补画动物、武器和风景。选中可攻击的敌人后，完成准备即可起手。若队友已开怪，优先打出第一发。倒计时依照起手计划处理空画布并预读彩虹点滴。脱战彩绘实测瞬发，公共复唱 1.5 秒。
- 满级优先把五层绘灵幻景用在减色魔法、天星棱光与彗星之黑，接瞬发彩虹和重锤三连。动物构想与肖像在团辅、充能上限和肖像覆盖之间调度。
- 平时按以太色调接续红绿蓝或青黄紫，按充能和下次团辅补画。通过黑白颜料、已预备的重锤和即刻咏唱维持移动输出。
- 启用宿主目标选择器后，副本战斗中按下一发范围魔法或能力技的预期总威力选择施法对象，圆形按目标周围五米计算，彩虹点滴及两种肖像按玩家朝向的 25×4 雅尔姆直线计算。评分计入副目标威力衰减、碰撞箱、射程与副本排除规则，收益相同时保留当前目标。独立选择的施法对象不会切换硬目标。
- 群体填充按可用的圆形覆盖与技能解锁等级选择。关闭群攻会停用带溅射的技能，单体调色魔法继续循环。
- 开启宿主「自动减伤」后，对可达的团伤读条来源使用昏乱。已有坦培拉涂层且附近有队友时可直接转为油性坦培拉涂层。无法使用昏乱时先上个人盾，达到有效等级 88 且赶得上下一个插槽时再转团盾。
- `PictomancerAI.jobpack.dll` 提供 `palette`、`paint`、`canvasFlags` 和 `creatureFlags` 时间轴字段。减色混合与色调反转在国服可显示为零秒，ACR 按状态是否存在判断。

机制与威力以国服 EXD 和实机为准。满级爆发结构参考 [The Balance 绘灵起手](https://www.thebalanceffxiv.com/jobs/casters/pictomancer/openers/) 和 [Icy Veins 7.55 循环](https://www.icy-veins.com/ffxiv/pictomancer-pve-dps-rotation-openers-abilities)。画布与状态机制另对照 [官方职业指南](https://na.finalfantasyxiv.com/jobguide/pictomancer/)。

## 验证

绘灵回归用例经宿主装载实际 ACR 和职业包，覆盖空画布倒计时、星空爆发、两分钟循环、等级同步和群攻开关。副本夹具验证了范围魔法与能力技可独立选择主目标，以及排除标记会否决有误伤风险的选点。模拟假设角色在星空艺术空间内。木桩结果适用于持续可攻击的单体场景。副本停机、移动和团队开辅时点会改变技能排序。

2026-12-07 在国服 100 级木人上，以约 2.45 秒基础 GCD 验证了从空画布起手的 15 秒倒计时。两轮星空相隔 121.63 秒，每轮均在星空增伤消失前收到第九个 GCD 的动作确认。首轮使用莫古力激流，第二轮将马蒂恩惩罚留进星空。测试期间用 DalamudMCP 暂停 RotationSolver，并在结束时确认木人仇恨已清空。

```powershell
dotnet test acr/test/AEAssist4.CombatRoutine.AcrTests -c Debug -p:Platform=x64 --filter "FullyQualifiedName~Pictomancer"
```
