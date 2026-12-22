using System.Diagnostics;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Simulator.Mocks;
using AEAssist4.Trust;
using AEAssist4.Trust.EncounterSdk;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// 验证 Trust v4 Phase 1B：
/// 1) 8 人确定性 <see cref="PartyPositionResolver"/> 在 8 台客户端乱序视角下 100% 比特级一致、零冲突且 0 B GC，
///    并与 <see cref="CombinatorialSlotSolver"/> 联立产出跨客户端完全一致的 8 人槽位双射；
/// 2) <see cref="SlotUptimeAffinity"/> 在合法候选集内自动最大化近战/法系/远敏输出保持，同时严守
///    <c>PreferredPosition</c>/<c>AllowedPositions</c> 攻略硬约束；
/// 3) 同副本多攻略方案契约（<see cref="EncounterStrategyCatalog"/> / <see cref="EncounterStrategyRuntime"/>）、
///    <see cref="TrustSettings.EncounterStrategies"/> 持久化与 <c>/ae trust strat</c> 命令切换闭环。
/// </summary>
public sealed class TrustPartyPositionAndStrategyTests
{
    private readonly record struct RaidPlayerSpec(
        ulong EntityId,
        JobId JobId,
        JobRole Role,
        Vector3 PositionYalms);

    [Fact]
    public void PartyPositionResolverAndSlotSolver_EightShuffledClientPerspectivesAgreeBitForBitWithZeroConflicts()
    {
        // 标准 8 人队：包含同桶双人（WAR+PLD、WHM+SGE、SAM+DRG）及远敏+法系（BRD+BLM）。
        var partySpecs = new RaidPlayerSpec[]
        {
            new(1001UL, JobId.Warrior, JobRole.Tank, new Vector3(0f, 0f, -2f)),
            new(1002UL, JobId.Paladin, JobRole.Tank, new Vector3(0f, 0f, -2f)),
            new(1003UL, JobId.WhiteMage, JobRole.Healer, new Vector3(0f, 0f, 2f)),
            new(1004UL, JobId.Sage, JobRole.Healer, new Vector3(0f, 0f, 2f)),
            new(1005UL, JobId.Samurai, JobRole.MeleeDps, new Vector3(-2f, 0f, 0f)),
            new(1006UL, JobId.Dragoon, JobRole.MeleeDps, new Vector3(2f, 0f, 0f)),
            new(1007UL, JobId.Bard, JobRole.RangedDps, new Vector3(-4f, 0f, 4f)),
            new(1008UL, JobId.BlackMage, JobRole.MagicDps, new Vector3(4f, 0f, 4f)),
        };

        // 8 台客户端各自使用完全不同的 PartyList 局部乱序排列。
        int[][] clientPermutations =
        [
            [0, 1, 2, 3, 4, 5, 6, 7],
            [1, 7, 5, 3, 0, 6, 4, 2],
            [2, 4, 6, 0, 7, 5, 3, 1],
            [3, 0, 7, 2, 5, 1, 6, 4],
            [4, 6, 1, 7, 2, 0, 5, 3],
            [5, 2, 0, 6, 3, 7, 1, 4],
            [6, 3, 5, 1, 4, 2, 7, 0],
            [7, 5, 4, 6, 1, 3, 2, 0]
        ];

        // 构造完全对称的 8 槽位（所有人起跑点均归零且不设 PreferredPosition，专门考验无偏对称破缺！）。
        var symmetricSlots = new ChoreographySlotCandidate[8];
        for (var s = 0; s < 8; s++)
        {
            var angle = s * (MathF.PI / 4f);
            symmetricSlots[s] = new ChoreographySlotCandidate
            {
                SlotIndex = (byte)s,
                AnchorXZ = new Vector2(MathF.Sin(angle) * 10f, MathF.Cos(angle) * 10f),
                IsVitalSlot = true
            };
        }

        var hungarianRule = SlotAssignmentRule.Create(
            ruleId: 1001,
            stageIndex: 0,
            activateAtSec: 0f,
            resolveAtSec: 10f,
            SlotAssignmentMode.PriorityQueue,
            symmetricSlots);

        // 同时验证强耦合 Exact B&B（双人分摊职能配平）在 8 客户端乱序输入下也 100% 比特级一致。
        var coupledSlots = new ChoreographySlotCandidate[8];
        for (var g = 0; g < 4; g++)
        {
            var angle = g * (MathF.PI * 0.5f);
            var c = new Vector2(MathF.Sin(angle) * 9f, MathF.Cos(angle) * 9f);
            coupledSlots[g * 2] = new ChoreographySlotCandidate
            {
                SlotIndex = (byte)(g * 2),
                AnchorXZ = c + new Vector2(-0.6f, 0f),
                PairGroupId = (byte)(g + 1)
            };
            coupledSlots[(g * 2) + 1] = new ChoreographySlotCandidate
            {
                SlotIndex = (byte)((g * 2) + 1),
                AnchorXZ = c + new Vector2(0.6f, 0f),
                PairGroupId = (byte)(g + 1)
            };
        }

        var coupledRule = SlotAssignmentRule.Create(
            ruleId: 1002,
            stageIndex: 0,
            activateAtSec: 0f,
            resolveAtSec: 12f,
            SlotAssignmentMode.RoleBalancedPairStack,
            coupledSlots,
            enforceRoleBalance: true);

        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var resolver = new PartyPositionResolver();

        Dictionary<ulong, PartyPosition>? baselineRoster = null;
        Dictionary<ulong, Vector2>? baselineHungarian = null;
        Dictionary<ulong, Vector2>? baselineCoupled = null;

        for (var clientIdx = 0; clientIdx < 8; clientIdx++)
        {
            var perm = clientPermutations[clientIdx];
            var selfSpec = partySpecs[perm[0]];
            var frame = BuildFrameFromPerspective(partySpecs, perm);

            var roster = resolver.Resolve(in frame);
            Assert.True(roster.IsCollisionFree);
            Assert.Equal(8, roster.Count);
            Assert.Equal(PartyPositionMask.All, roster.AssignedPositionMask);
            Assert.Equal(selfSpec.EntityId, roster.SelfEntityId);
            Assert.Equal(roster.GetPosition(selfSpec.EntityId), roster.SelfPosition);

            // 验证双向查找严格互逆。
            var currentRosterMap = new Dictionary<ulong, PartyPosition>(8);
            for (var p = (int)PartyPosition.MT; p <= (int)PartyPosition.D4; p++)
            {
                var pos = (PartyPosition)p;
                Assert.True(roster.TryGetEntityId(pos, out var eid));
                Assert.Equal(pos, roster.GetPosition(eid));
                currentRosterMap[eid] = pos;
            }

            // 用该客户端乱序的成员数组喂给 CombinatorialSlotSolver（刻意把起跑点全部设为原点，放大对称冲突风险）。
            var slotMembers = new SlotMemberState[8];
            for (var i = 0; i < 8; i++)
            {
                var spec = partySpecs[perm[i]];
                slotMembers[i] = new SlotMemberState
                {
                    EntityId = spec.EntityId,
                    PartyPosition = roster.GetPosition(spec.EntityId),
                    Role = spec.Role,
                    PositionXZ = Vector2.Zero,
                    IsAlive = true,
                    IsSelf = i == 0
                };
            }

            var hungarianSolver = new CombinatorialSlotSolver();
            var hRes = hungarianSolver.Solve(in hungarianRule, strategy, slotMembers, nowSec: 0f);
            Assert.Equal(SlotSolveMode.HungarianIndependent, hRes.Mode);
            Assert.Equal(8, hRes.AssignmentCount);

            var currentHungarian = ExtractAnchorMap(in hRes);
            Assert.Equal(8, new HashSet<Vector2>(currentHungarian.Values).Count);

            var coupledSolver = new CombinatorialSlotSolver();
            var cRes = coupledSolver.Solve(in coupledRule, strategy, slotMembers, nowSec: 0f);
            Assert.Equal(SlotSolveMode.ExactBranchAndBound, cRes.Mode);
            Assert.Equal(8, cRes.AssignmentCount);

            var currentCoupled = ExtractAnchorMap(in cRes);
            Assert.Equal(8, new HashSet<Vector2>(currentCoupled.Values).Count);

            if (baselineRoster is null)
            {
                baselineRoster = currentRosterMap;
                baselineHungarian = currentHungarian;
                baselineCoupled = currentCoupled;
            }
            else
            {
                Assert.Equal(baselineRoster, currentRosterMap);
                Assert.Equal(baselineHungarian, currentHungarian);
                Assert.Equal(baselineCoupled, currentCoupled);
            }
        }

        // 确认标准职业桶排序：WAR=MT, PLD=ST, WHM=H1, SGE=H2, SAM=D1, DRG=D2, BRD=D3, BLM=D4。
        Assert.Equal(PartyPosition.MT, baselineRoster![1001UL]);
        Assert.Equal(PartyPosition.ST, baselineRoster[1002UL]);
        Assert.Equal(PartyPosition.H1, baselineRoster[1003UL]);
        Assert.Equal(PartyPosition.H2, baselineRoster[1004UL]);
        Assert.Equal(PartyPosition.D1, baselineRoster[1005UL]);
        Assert.Equal(PartyPosition.D2, baselineRoster[1006UL]);
        Assert.Equal(PartyPosition.D3, baselineRoster[1007UL]);
        Assert.Equal(PartyPosition.D4, baselineRoster[1008UL]);

        // 零堆分配验证（热身 + 200 次稳态解析）。
        var perfFrame = BuildFrameFromPerspective(partySpecs, clientPermutations[3]);
        for (var w = 0; w < 16; w++)
            resolver.Resolve(in perfFrame);

        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var countSum = 0;
        for (var i = 0; i < 200; i++)
        {
            var r = resolver.Resolve(in perfFrame);
            countSum += r.Count;
        }
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
        Assert.Equal(200 * 8, countSum);
    }

    [Fact]
    public void PartyPositionResolver_DuplicateJobsBreakTiesByEntityIdAndHonorExplicitOverridesAndWorldViewQueries()
    {
        // 双同职业（2 WAR / 2 WHM / 2 SAM / 1 BRD / 1 BLM），验证 EntityId 破对称与显式标位覆写。
        var specs = new RaidPlayerSpec[]
        {
            new(5020UL, JobId.Warrior, JobRole.Tank, Vector3.Zero),
            new(5010UL, JobId.Warrior, JobRole.Tank, Vector3.Zero),
            new(5040UL, JobId.WhiteMage, JobRole.Healer, Vector3.Zero),
            new(5030UL, JobId.WhiteMage, JobRole.Healer, Vector3.Zero),
            new(5060UL, JobId.Samurai, JobRole.MeleeDps, Vector3.Zero),
            new(5050UL, JobId.Samurai, JobRole.MeleeDps, Vector3.Zero),
            new(5070UL, JobId.Bard, JobRole.RangedDps, Vector3.Zero),
            new(5080UL, JobId.BlackMage, JobRole.MagicDps, Vector3.Zero),
        };

        var resolver = new PartyPositionResolver();
        var frameA = BuildFrameFromPerspective(specs, [0, 1, 2, 3, 4, 5, 6, 7]);
        var frameB = BuildFrameFromPerspective(specs, [7, 5, 3, 1, 6, 4, 2, 0]);

        var rosterA = resolver.Resolve(in frameA);
        var rosterB = resolver.Resolve(in frameB);
        Assert.Equal(PartyPosition.MT, rosterA.GetPosition(5010UL));
        Assert.Equal(PartyPosition.ST, rosterA.GetPosition(5020UL));
        Assert.Equal(PartyPosition.H1, rosterA.GetPosition(5030UL));
        Assert.Equal(PartyPosition.H2, rosterA.GetPosition(5040UL));
        Assert.Equal(PartyPosition.D1, rosterA.GetPosition(5050UL));
        Assert.Equal(PartyPosition.D2, rosterA.GetPosition(5060UL));
        Assert.Equal(rosterA.GetPosition(5010UL), rosterB.GetPosition(5010UL));
        Assert.Equal(rosterA.GetPosition(5020UL), rosterB.GetPosition(5020UL));

        // 显式按 EntityId 交换 MT/ST（5020 -> MT）应覆盖自动推导且在两台客户端一致。
        var overrides = new PartyPositionOverrideTable();
        overrides.ExplicitRosterByEntityId[5020UL] = PartyPosition.MT;
        var overrideA = resolver.Resolve(in frameA, overrides);
        var overrideB = resolver.Resolve(in frameB, overrides);
        Assert.Equal(PartyPosition.MT, overrideA.GetPosition(5020UL));
        Assert.Equal(PartyPosition.ST, overrideA.GetPosition(5010UL));
        Assert.Equal(PartyPosition.MT, overrideB.GetPosition(5020UL));
        Assert.Equal(PartyPosition.ST, overrideB.GetPosition(5010UL));

        // 回填 PartyMemberSnapshot.ResolvedPartyPosition 并验证 EncounterWorldView 零分配查询。
        var partySnapshots = frameA.Party.ToArray();
        overrideA.ApplyTo(partySnapshots);
        Assert.All(partySnapshots, pm => Assert.Equal(overrideA.GetPosition(pm.ObjectId), pm.ResolvedPartyPosition));

        var actors = new EncounterActor[8];
        for (var i = 0; i < 8; i++)
        {
            var entry = overrideA.GetEntry(i);
            actors[i] = new EncounterActor
            {
                EntityId = entry.EntityId,
                PartySlot = i,
                PartyPosition = entry.PartyPosition,
                Role = entry.Role,
                IsPlayer = true
            };
        }

        var world = new EncounterWorldView
        {
            Player = actors[0],
            PlayerSlot = 0,
            Party = actors
        };

        Assert.Equal(PartyPosition.MT, world.GetPartyPosition(0));
        Assert.Equal(PartyPosition.MT, world.GetEntityPartyPosition(5020UL));
        Assert.True(world.TryFindEntityByPartyPosition(PartyPosition.ST, out var stId));
        Assert.Equal(5010UL, stId);
        Assert.False(world.TryFindEntityByPartyPosition(PartyPosition.None, out _));
    }

    [Fact]
    public void CombinatorialSlotSolver_UptimeAffinityOptimizesRolePlacementWhileRespectingHardStrategyConstraints()
    {
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var solver = new CombinatorialSlotSolver();

        // 场景 A：2 个近战内圈（MeleeMaxUptime）、1 个原地少移动法系槽（CasterLowMove）、1 个远端引导槽（OuterBait）。
        var uptimeSlots = new ChoreographySlotCandidate[]
        {
            new() { SlotIndex = 0, AnchorXZ = new Vector2(-3f, -3f), UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime },
            new() { SlotIndex = 1, AnchorXZ = new Vector2(3f, -3f), UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime },
            new() { SlotIndex = 2, AnchorXZ = new Vector2(0f, 8f), UptimeAffinity = SlotUptimeAffinity.CasterLowMove },
            new() { SlotIndex = 3, AnchorXZ = new Vector2(0f, 18f), UptimeAffinity = SlotUptimeAffinity.OuterBait }
        };

        // 故意把 D3 放在内圈附近、D1 放在外圈附近、D4 放在原地附近，验证 Uptime 亲和将 D1/D2 放入内圈、D4 留原地、D3 去远端引导。
        var dpsMembers = new SlotMemberState[]
        {
            new() { EntityId = 3001UL, PartyPosition = PartyPosition.D1, Role = JobRole.MeleeDps, PositionXZ = new Vector2(0f, 15f), IsAlive = true, IsSelf = true },
            new() { EntityId = 3002UL, PartyPosition = PartyPosition.D2, Role = JobRole.MeleeDps, PositionXZ = new Vector2(0f, 12f), IsAlive = true },
            new() { EntityId = 3003UL, PartyPosition = PartyPosition.D3, Role = JobRole.RangedDps, PositionXZ = new Vector2(-2f, -2f), IsAlive = true },
            new() { EntityId = 3004UL, PartyPosition = PartyPosition.D4, Role = JobRole.MagicDps, PositionXZ = new Vector2(0.5f, 8f), IsAlive = true }
        };

        var uptimeRule = SlotAssignmentRule.Create(
            ruleId: 2001,
            stageIndex: 0,
            activateAtSec: 0f,
            resolveAtSec: 10f,
            SlotAssignmentMode.PriorityQueue,
            uptimeSlots);

        var uptimeRes = solver.Solve(in uptimeRule, strategy, dpsMembers, nowSec: 0f);
        Assert.Equal(SlotSolveMode.HungarianIndependent, uptimeRes.Mode);
        Assert.Equal(4, uptimeRes.AssignmentCount);

        Assert.True(uptimeRes.TryGetAssignmentForEntity(3001UL, out var d1Assign));
        Assert.True(uptimeRes.TryGetAssignmentForEntity(3002UL, out var d2Assign));
        Assert.True(uptimeRes.TryGetAssignmentForEntity(3003UL, out var d3Assign));
        Assert.True(uptimeRes.TryGetAssignmentForEntity(3004UL, out var d4Assign));

        // D1/D2 必须分到两个内圈 MeleeMaxUptime 槽位（Z = -3）。
        Assert.Equal(-3f, d1Assign.AssignedAnchorXZ.Y);
        Assert.Equal(-3f, d2Assign.AssignedAnchorXZ.Y);
        Assert.NotEqual(d1Assign.AssignedAnchorXZ, d2Assign.AssignedAnchorXZ);
        // D4 必须留在原地 CasterLowMove 槽位（0, 8）。
        Assert.Equal(new Vector2(0f, 8f), d4Assign.AssignedAnchorXZ);
        // D3 必须承担远端 OuterBait 槽位（0, 18）。
        Assert.Equal(new Vector2(0f, 18f), d3Assign.AssignedAnchorXZ);

        // 同步验证 Exact Branch-and-Bound 路径同样支持 Uptime 亲和且耗时 <= 0.8ms、0 B 堆分配。
        var bbSlots = new ChoreographySlotCandidate[]
        {
            new() { SlotIndex = 0, AnchorXZ = new Vector2(-3f, -3f), PairGroupId = 1, UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime },
            new() { SlotIndex = 1, AnchorXZ = new Vector2(3f, -3f), PairGroupId = 2, UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime },
            new() { SlotIndex = 2, AnchorXZ = new Vector2(0f, 8f), PairGroupId = 1, UptimeAffinity = SlotUptimeAffinity.CasterLowMove },
            new() { SlotIndex = 3, AnchorXZ = new Vector2(0f, 18f), PairGroupId = 2, UptimeAffinity = SlotUptimeAffinity.OuterBait }
        };
        var bbRule = SlotAssignmentRule.Create(
            ruleId: 2002,
            stageIndex: 0,
            activateAtSec: 0f,
            resolveAtSec: 10f,
            SlotAssignmentMode.RoleBalancedPairStack,
            bbSlots,
            enforceRoleBalance: false);

        solver.ResetState();
        var bbRes = solver.Solve(in bbRule, strategy, dpsMembers, nowSec: 0f);
        Assert.Equal(SlotSolveMode.ExactBranchAndBound, bbRes.Mode);
        Assert.True(bbRes.TryGetAssignmentForEntity(3001UL, out var bbD1));
        Assert.True(bbRes.TryGetAssignmentForEntity(3002UL, out var bbD2));
        Assert.True(bbRes.TryGetAssignmentForEntity(3003UL, out var bbD3));
        Assert.True(bbRes.TryGetAssignmentForEntity(3004UL, out var bbD4));
        Assert.Equal(-3f, bbD1.AssignedAnchorXZ.Y);
        Assert.Equal(-3f, bbD2.AssignedAnchorXZ.Y);
        Assert.Equal(new Vector2(0f, 8f), bbD4.AssignedAnchorXZ);
        Assert.Equal(new Vector2(0f, 18f), bbD3.AssignedAnchorXZ);

        // 性能与 0 B GC 验证（B&B <= 0.8ms）。
        for (var w = 0; w < 16; w++)
        {
            solver.ResetState();
            solver.Solve(in bbRule, strategy, dpsMembers, nowSec: 0f);
        }
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var ts = Stopwatch.GetTimestamp();
        for (var iter = 0; iter < 100; iter++)
        {
            solver.ResetState();
            solver.Solve(in bbRule, strategy, dpsMembers, nowSec: 0f);
        }
        var avgMs = Stopwatch.GetElapsedTime(ts).TotalMilliseconds / 100.0;
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
        Assert.True(avgMs <= 0.8, $"Expected B&B uptime solve <= 0.8ms, measured {avgMs:F4}ms.");

        // 场景 B：当攻略显式锁死 PreferredPosition 与 AllowedPositions 时，严守攻略不被 Uptime 覆写！
        var lockedSlots = new ChoreographySlotCandidate[]
        {
            // 故意给 MeleeMaxUptime 槽锁死 PreferredPosition = D3 且仅允许远程；给 OuterBait 槽锁死 PreferredPosition = D1。
            new()
            {
                SlotIndex = 0,
                AnchorXZ = new Vector2(-3f, -3f),
                PreferredPosition = PartyPosition.D3,
                AllowedPositions = PartyPositionMask.Ranged,
                UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime
            },
            new()
            {
                SlotIndex = 1,
                AnchorXZ = new Vector2(3f, -3f),
                PreferredPosition = PartyPosition.D2,
                UptimeAffinity = SlotUptimeAffinity.MeleeMaxUptime
            },
            new()
            {
                SlotIndex = 2,
                AnchorXZ = new Vector2(0f, 8f),
                PreferredPosition = PartyPosition.D4,
                UptimeAffinity = SlotUptimeAffinity.CasterLowMove
            },
            new()
            {
                SlotIndex = 3,
                AnchorXZ = new Vector2(0f, 18f),
                PreferredPosition = PartyPosition.D1,
                UptimeAffinity = SlotUptimeAffinity.OuterBait
            }
        };

        var lockedRule = SlotAssignmentRule.Create(
            ruleId: 2003,
            stageIndex: 0,
            activateAtSec: 0f,
            resolveAtSec: 10f,
            SlotAssignmentMode.PriorityQueue,
            lockedSlots);

        solver.ResetState();
        var lockedRes = solver.Solve(in lockedRule, strategy, dpsMembers, nowSec: 0f);
        Assert.True(lockedRes.TryGetAssignmentForEntity(3003UL, out var lockedD3));
        Assert.True(lockedRes.TryGetAssignmentForEntity(3001UL, out var lockedD1));
        Assert.Equal(new Vector2(-3f, -3f), lockedD3.AssignedAnchorXZ);
        Assert.Equal(new Vector2(0f, 18f), lockedD1.AssignedAnchorXZ);
    }

    [Fact]
    public void EncounterMultiStrategy_SwitchesPresetsAndOverridesPersistsSettingsAndHandlesSlashCommands()
    {
        // 1. 未声明攻略的普通副本零开销退回默认策略。
        var plainModule = new PlainTestEncounterModule();
        Assert.False(plainModule.StrategyCatalog.HasStrategies);
        Assert.Same(EncounterStrategyCatalog.Empty, plainModule.StrategyCatalog);
        Assert.Same(EncounterStrategyRuntime.Default, plainModule.ActiveStrategy);

        // 2. 自定义带 2 套不同预设 + 2 个细粒度机制选项的副本模块。
        var module = new MultiStrategyTestEncounterModule();
        Assert.True(module.StrategyCatalog.HasStrategies);
        Assert.Equal(2, module.StrategyCatalog.Presets.Count);
        Assert.Equal(2, module.StrategyCatalog.Options.Count);

        // 默认激活首套预设（game8）。
        Assert.Equal("game8", module.ActiveStrategy.ActivePresetId);
        Assert.True(module.ActiveStrategy.PreferClockwise);
        Assert.Equal(0, module.ActiveStrategy.GetRoleRank(PartyPosition.H1));
        Assert.True(module.ActiveStrategy.IsOption("nael_lightning", "north"));
        Assert.Equal("game8", module.ActiveStrategy.GetOption("p3_trio"));

        // 切换至 moogle 预设并叠加单项覆写，验证立即生效且非法覆写值被安全忽略。
        var customSel = new EncounterStrategySelection
        {
            PresetId = "moogle",
            OptionOverrides =
            {
                ["nael_lightning"] = "fixed",
                ["p3_trio"] = "invalid_value_ignored"
            }
        };
        module.ApplyStrategySelection(customSel);
        Assert.Equal(1, module.StrategyChangedNotifications);
        Assert.Equal("moogle", module.ActiveStrategy.ActivePresetId);
        Assert.False(module.ActiveStrategy.PreferClockwise);
        Assert.Equal(0, module.ActiveStrategy.GetRoleRank(PartyPosition.MT));
        Assert.True(module.ActiveStrategy.IsOption("nael_lightning", "fixed"));
        Assert.Equal("moogle", module.ActiveStrategy.GetOption("p3_trio"));

        // 稳态热路径查询 0 B 堆分配验证。
        for (var w = 0; w < 16; w++)
        {
            _ = module.ActiveStrategy.GetOption("nael_lightning");
            _ = module.ActiveStrategy.IsOption("p3_trio", "moogle");
            _ = module.ActiveStrategy.GetRoleRank(PartyPosition.D1);
        }
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var validHits = 0;
        for (var i = 0; i < 200; i++)
        {
            if (string.Equals(module.ActiveStrategy.GetOption("nael_lightning"), "fixed", StringComparison.Ordinal)
                && module.ActiveStrategy.IsOption("p3_trio", "moogle")
                && module.ActiveStrategy.GetRoleRank(PartyPosition.D1) == 4)
            {
                validHits++;
            }
        }
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, allocAfter - allocBefore);
        Assert.Equal(200, validHits);

        // 3. TrustSettings.EncounterStrategies 持久化序列化与反序列化恢复。
        using var dir = new TemporaryDirectory();
        var plugin = new MockPluginInterface(null!, dir.Path);
        var config = new Configuration();
        config.Trust.EncounterStrategies["ucob"] = customSel.Clone();
        config.Trust.Normalize();
        config.Save(plugin);

        var reloaded = Assert.IsType<Configuration>(new MockPluginInterface(null!, dir.Path).GetPluginConfig());
        reloaded.Normalize();
        var effectiveUcob = reloaded.Trust.GetEffectiveSelection("ucob");
        Assert.Equal("moogle", effectiveUcob.PresetId);
        Assert.Equal("fixed", effectiveUcob.OptionOverrides["nael_lightning"]);

        // 未独立配置的副本回落至全局 ActiveStrategyProfileId。
        var effectiveOther = reloaded.Trust.GetEffectiveSelection("fru");
        Assert.Equal(TrustSettings.StrategyProfileGame8, effectiveOther.PresetId);
        Assert.Empty(effectiveOther.OptionOverrides);

        // 4. 完整 DI 容器下验证 /ae trust strat [presetId|reset] 命令切换与落盘。
        var chatMessages = new List<string>();
        var chatErrors = new List<string>();
        var host = new MockDalamudHost(new SimulatedCombatWorld());
        var chatGui = DispatchProxyStub.Create<IChatGui>((method, args) =>
        {
            if (method.Name == "Print" && args is { Length: > 0 })
                chatMessages.Add(args[0]?.ToString() ?? string.Empty);
            else if (method.Name == "PrintError" && args is { Length: > 0 })
                chatErrors.Add(args[0]?.ToString() ?? string.Empty);
            return null;
        });

        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(host);
        ServiceRegistrar.Register(services);
        services.AddSingleton<IDalamudPluginInterface>(plugin);
        services.AddSingleton(chatGui);

        using var provider = services.BuildServiceProvider();
        var encounterHost = provider.GetRequiredService<TrustEncounterHost>();
        var hostConfig = provider.GetRequiredService<Configuration>();
        var commands = provider.GetRequiredService<HostCommandService>();

        var liveModule = new MultiStrategyTestEncounterModule();
        encounterHost.ActivateModule(liveModule, "ucob", territoryId: 733u);

        // 无参打印当前副本可选攻略与激活预设。
        commands.Dispatch("trust strat");
        Assert.NotEmpty(chatMessages);
        Assert.Contains("ucob", chatMessages[^1], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("game8", chatMessages[^1], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("moogle", chatMessages[^1], StringComparison.OrdinalIgnoreCase);

        // 切换至 moogle 并持久化。
        commands.Dispatch("trust strat moogle");
        Assert.Equal("moogle", liveModule.ActiveStrategy.ActivePresetId);
        Assert.False(liveModule.ActiveStrategy.PreferClockwise);
        Assert.Equal("moogle", hostConfig.Trust.GetEffectiveSelection("ucob").PresetId);

        // 未知预设报错且不污染状态。
        var errBefore = chatErrors.Count;
        commands.Dispatch("trust strat nonexistent");
        Assert.Equal(errBefore + 1, chatErrors.Count);
        Assert.Equal("moogle", liveModule.ActiveStrategy.ActivePresetId);

        // 重置恢复默认预设并移除副本独立覆盖。
        commands.Dispatch("trust strat reset");
        Assert.Equal("game8", liveModule.ActiveStrategy.ActivePresetId);
        Assert.True(liveModule.ActiveStrategy.PreferClockwise);
        Assert.False(hostConfig.Trust.EncounterStrategies.ContainsKey("ucob"));
    }

    private static CombatFrame BuildFrameFromPerspective(RaidPlayerSpec[] specs, int[] permutation)
    {
        var self = specs[permutation[0]];
        var party = new PartyMemberSnapshot[permutation.Length - 1];
        for (var i = 1; i < permutation.Length; i++)
        {
            var m = specs[permutation[i]];
            party[i - 1] = new PartyMemberSnapshot(
                Slot: (byte)(i + 1),
                ObjectId: m.EntityId,
                JobId: m.JobId,
                Level: 100,
                CurrentHp: 100_000,
                MaxHp: 100_000,
                CurrentMp: 10_000,
                MaxMp: 10_000,
                IsDead: false)
            {
                Role = m.Role,
                PositionYalms = m.PositionYalms
            };
        }

        var player = new PlayerSnapshot(
            ObjectId: self.EntityId,
            JobId: self.JobId,
            Level: 100,
            PositionYalms: self.PositionYalms,
            FacingRadians: 0f,
            CurrentHp: 100_000,
            MaxHp: 100_000,
            CurrentMp: 10_000,
            MaxMp: 10_000,
            IsDead: false,
            InCombat: true)
        {
            Role = self.Role,
            PartyPosition = PartyPosition.None
        };

        return new CombatFrame(
            Header: new CombatFrameHeader(SampledAtMs: 1000L, TerritoryId: 733u, RuntimeSessionId: 1UL),
            Player: player,
            CurrentTarget: new CurrentTargetSnapshot(null),
            Party: party,
            Entities: ReadOnlyMemory<EntitySnapshot>.Empty,
            Statuses: ReadOnlyMemory<StatusSnapshot>.Empty,
            JobGauge: null,
            ActionStates: ReadOnlyMemory<ActionStateSnapshot>.Empty,
            Encounter: default,
            ExecutionWindow: default,
            Events: default,
            ExecutionHistory: default,
            PriorityRequestHistory: default,
            TargetMemory: default);
    }

    private static Dictionary<ulong, Vector2> ExtractAnchorMap(in SlotSolveResult result)
    {
        var map = new Dictionary<ulong, Vector2>(result.AssignmentCount);
        for (var i = 0; i < result.AssignmentCount; i++)
        {
            var assign = result.GetAssignment(i);
            map[assign.EntityId] = assign.AssignedAnchorXZ;
        }
        return map;
    }

    private sealed class PlainTestEncounterModule : EncounterModule
    {
        public PlainTestEncounterModule() : base(SdkArenaBounds.Circle(Vector2.Zero, 20f)) { }
    }

    private sealed class MultiStrategyTestEncounterModule : EncounterModule
    {
        public MultiStrategyTestEncounterModule() : base(SdkArenaBounds.Circle(Vector2.Zero, 20f)) { }

        public int StrategyChangedNotifications { get; private set; }

        protected override void DeclareStrategies(IEncounterStrategyBuilder builder)
        {
            builder
                .AddOption("nael_lightning", "nael_lightning", ["north", "south", "fixed"], "north")
                .AddOption("p3_trio", "p3_trio", ["game8", "moogle", "uptime"], "game8")
                .AddPreset(
                    presetId: "game8",
                    displayCode: "Game8",
                    rolePriorityOrder:
                    [
                        PartyPosition.H1, PartyPosition.MT, PartyPosition.ST, PartyPosition.D1,
                        PartyPosition.D2, PartyPosition.D3, PartyPosition.D4, PartyPosition.H2
                    ],
                    preferClockwise: true,
                    optionValues: new Dictionary<string, string>
                    {
                        ["nael_lightning"] = "north",
                        ["p3_trio"] = "game8"
                    })
                .AddPreset(
                    presetId: "moogle",
                    displayCode: "Moogle",
                    rolePriorityOrder:
                    [
                        PartyPosition.MT, PartyPosition.ST, PartyPosition.H1, PartyPosition.H2,
                        PartyPosition.D1, PartyPosition.D2, PartyPosition.D3, PartyPosition.D4
                    ],
                    preferClockwise: false,
                    optionValues: new Dictionary<string, string>
                    {
                        ["nael_lightning"] = "south",
                        ["p3_trio"] = "moogle"
                    });
        }

        protected override void OnStrategyChanged(EncounterStrategyRuntime activeStrategy)
        {
            StrategyChangedNotifications++;
        }
    }
}
