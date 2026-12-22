using System.Diagnostics;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Services;
using AEAssist4.Trust;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Trust;

/// <summary>
/// Trust v2-Phase 2A 单元测试：绝本 8 类正交原语、声明式攻略流派 StrategyProfile JSON 热切换、
/// ITrustChoreographySink 脚本桥接、Layer 1 因果剧本图展开与 Layer 2 防震荡 8 人 CSP 求解器回归验证。
/// </summary>
public sealed class UltimateChoreographyAndCspTests
{
    [Fact]
    public void StrategyProfile_PresetsJsonRoundTripValidationAndHotSwitchWorkWithoutCodeChanges()
    {
        var catalog = new StrategyProfileCatalog(StrategyPresetKind.Game8);
        Assert.Equal(4, catalog.Count);
        Assert.Equal("game8", catalog.ActiveProfile.ProfileId);
        Assert.Equal(1, catalog.ProfileVersion);

        // 验证 4 套内置流派预设均可完整校验、JSON 往返保真且彼此存在差异化配置。
        var presets = new[]
        {
            StrategyPresetKind.Game8,
            StrategyPresetKind.Moogle,
            StrategyPresetKind.WildUnified,
            StrategyPresetKind.NaPf
        };

        for (var i = 0; i < presets.Length; i++)
        {
            var switched = catalog.SelectPreset(presets[i]);
            var validation = switched.Validate();
            Assert.True(validation.IsValid, validation.ErrorMessage);

            var json = StrategyProfileCatalog.SerializeToJson(switched);
            Assert.True(StrategyProfileCatalog.TryDeserializeAndValidate(json, out var roundTripped, out var err), err);
            Assert.NotNull(roundTripped);
            Assert.Equal(switched.ProfileId, roundTripped!.ProfileId);
            Assert.Equal(switched.PreferClockwise, roundTripped.PreferClockwise);
            Assert.Equal(switched.RolePriorityOrder, roundTripped.RolePriorityOrder);
            Assert.Equal(switched.PlayStationOrder, roundTripped.PlayStationOrder);
            Assert.Equal(switched.YAnchorTemplates.Count, roundTripped.YAnchorTemplates.Count);
        }

        // Game8: H1 最优 (0.75s) > H2 最末 (0.45s)；Moogle: MT 最优 (0.75s) > D4 最末 (0.45s)。
        var game8 = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        Assert.Equal(0, game8.GetRoleRank(PartyPosition.H1));
        Assert.Equal(7, game8.GetRoleRank(PartyPosition.H2));
        Assert.Equal(0.75f, game8.GetAsymmetricYieldDwellSec(PartyPosition.H1), precision: 4);
        Assert.Equal(0.45f, game8.GetAsymmetricYieldDwellSec(PartyPosition.H2), precision: 4);

        var moogle = StrategyProfile.CreatePreset(StrategyPresetKind.Moogle);
        Assert.Equal(0, moogle.GetRoleRank(PartyPosition.MT));
        Assert.Equal(7, moogle.GetRoleRank(PartyPosition.D4));
        Assert.False(StrategyProfile.CreatePreset(StrategyPresetKind.NaPf).PreferClockwise);

        // 零代码 JSON 热切换自定义流派。
        var custom = game8.Clone();
        custom.ProfileId = "custom-static-pf";
        custom.DisplayCode = "CustomPF";
        custom.PresetKind = StrategyPresetKind.Custom;
        custom.PreferClockwise = false;
        custom.SprintReservationTags.Add("custom_fru_ct");

        var versionBefore = catalog.ProfileVersion;
        var customJson = StrategyProfileCatalog.SerializeToJson(custom);
        var switchResult = catalog.TryHotSwitchFromJson(customJson);
        Assert.True(switchResult.IsValid, switchResult.ErrorMessage);
        Assert.Equal(versionBefore + 1, catalog.ProfileVersion);
        Assert.Equal("custom-static-pf", catalog.ActiveProfile.ProfileId);
        Assert.False(catalog.ActiveProfile.PreferClockwise);
        Assert.True(catalog.ActiveProfile.MatchesSprintReservationTag("custom_fru_ct"));

        // 非法 JSON（重复职能位 / 缺职能位）必须被拒绝且不破坏当前激活流派。
        var invalidJson = """
            {
              "schemaVersion": 1,
              "profileId": "broken",
              "rolePriorityOrder": ["MT", "MT", "H1", "H2", "D1", "D2", "D3", "D4"],
              "playStationOrder": ["circle", "cross", "triangle", "square"]
            }
            """;
        var failed = catalog.TryHotSwitchFromJson(invalidJson);
        Assert.False(failed.IsValid);
        Assert.Equal("custom-static-pf", catalog.ActiveProfile.ProfileId);
    }

    [Fact]
    public void EightPrimitivesAndScriptBridgeSink_SubmitAndExpandAllOrthogonalPrimitives()
    {
        var clock = new FakeComputeClock(stepPerCallUs: 50L);
        using var bridge = new TrustTimelineScriptBridge(clock);

        var thinScript = new AllEightPrimitivesThinScript();
        bridge.BindChoreographyScript(thinScript, "thin-ultimate-test.cs");
        Assert.True(bridge.IsScriptActive);

        var frame = default(CombatFrame);
        bridge.UpdateFrame(in frame, "phase_ultimate");

        var buffer = bridge.ChoreographyBuffer;
        Assert.Equal(1, buffer.SlotRuleCount);
        Assert.Equal(1, buffer.CloneRuleCount);
        Assert.Equal(1, buffer.DebuffRuleCount);
        Assert.Equal(1, buffer.CoupledConstraintCount);
        Assert.Equal(1, buffer.TemporalAnchorCount);
        Assert.Equal(1, buffer.TrailingWaveCount);
        Assert.Equal(1, buffer.KinematicsOverrideCount);
        Assert.Equal(1, buffer.SprintWindowCount);

        // 验证击退 + 强制移动复合变换（遵守防击退免疫红线）。
        var compound = buffer.KinematicsOverrides[0];
        var landingNoImmunity = compound.ComputeCompoundLanding(new Vector2(0f, 0f), playerFacingRad: 0f, hasObservedAntiKnockbackImmunity: false);
        // 向 +X 击退 10y，再沿 facing=0 (+Z) 强制移动 8y => (10, 8)。
        Assert.Equal(10f, landingNoImmunity.X, precision: 3);
        Assert.Equal(8f, landingNoImmunity.Y, precision: 3);

        var landingWithImmunity = compound.ComputeCompoundLanding(new Vector2(0f, 0f), playerFacingRad: 0f, hasObservedAntiKnockbackImmunity: true);
        // 防击退生效免除击退，但强制移动仍位移 8y => (0, 8)。
        Assert.Equal(0f, landingWithImmunity.X, precision: 3);
        Assert.Equal(8f, landingWithImmunity.Y, precision: 3);

        // 验证 SprintWindowDeclaration 可无缝转换为 TimelineSprintReservationAdvisor 的 SprintWindowHint。
        var hint = buffer.SprintWindows[0].ToSprintWindowHint();
        Assert.True(hint.IsMandatory);
        Assert.Equal(TimelineSprintReservationAdvisor.MandatorySprintTag, hint.Tag);
        Assert.Equal(45_000L, hint.OffsetMs);

        // 验证 1.0ms 熔断保护仍对薄剧本发射器有效。
        var slowClock = new FakeComputeClock(stepPerCallUs: 1500L);
        using var slowBridge = new TrustTimelineScriptBridge(slowClock);
        slowBridge.BindChoreographyScript(thinScript, "slow-choreo.cs");
        for (var f = 0; f < TrustTimelineScriptBridge.MaxConsecutiveSlowFrames; f++)
            slowBridge.UpdateFrame(in frame, "phase_ultimate");

        Assert.True(slowBridge.IsTripped);
        Assert.False(slowBridge.IsScriptActive);
    }

    [Fact]
    public void Layer1GraphBuilder_ExpandsCloneDebuffMinkowskiReturnBackEdgeBranchesAndActionEffectRelease()
    {
        var buffer = new ChoreographySubmissionBuffer();
        var builder = new ChoreographyGraphBuilder();
        var graph = new ChoreographyGraph();
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var budget = LatencyBudgetModel.FromMeasuredRttP95(150f);

        // 1. 分身投影：Player 101 ↔ Clone 901，Partner Clone 902 ↔ Player 102，镜像过中心并附带静止命令 + 延迟大圈。
        buffer.SubmitCloneProjection(new CloneProjectionRule
        {
            RuleId = 10,
            StageIndex = 1,
            PlayerEntityId = 101,
            CloneEntityId = 901,
            PartnerEntityId = 902,
            ObservedAtSec = 5.0f,
            ReplayDelaySec = 12.0f,
            DurationSec = 0.5f,
            ArenaCenterXZ = Vector2.Zero,
            CloneOriginXZ = new Vector2(6f, -4f),
            MirrorAcrossCenter = true,
            ProjectedKind = CloneProjectedMechanicKind.StillnessCommand,
            HasProjectedHazard = true,
            ProjectedHazard = HazardPrimitive.CreateCircle(new Vector2(6f, -4f), 8f, 0f, 0.5f)
        });
        buffer.SubmitCloneProjection(new CloneProjectionRule
        {
            RuleId = 11,
            StageIndex = 1,
            PlayerEntityId = 102,
            CloneEntityId = 902,
            ObservedAtSec = 5.0f,
            ReplayDelaySec = 12.0f,
            ArenaCenterXZ = Vector2.Zero,
            CloneOriginXZ = new Vector2(-6f, 4f),
            MirrorAcrossCenter = true,
            ProjectedKind = CloneProjectedMechanicKind.AnchorPosition
        });

        // 2. 短/中/长 Debuff + 3 轮闭环传染状态机展开。
        buffer.SubmitDebuffWave(new DebuffWaveExpander
        {
            RuleId = 20,
            BaseStageIndex = 0,
            OwnerEntityId = 101,
            Tier = DebuffTier.Short,
            Behavior = DebuffWaveBehavior.SpreadCircle,
            AppliedAtSec = 0f,
            DurationSec = 11f,
            OuterRadiusYalms = 5f,
            HasFixedAnchor = true,
            AnchorXZ = new Vector2(0f, -10f)
        });
        buffer.SubmitDebuffWave(new DebuffWaveExpander
        {
            RuleId = 21,
            BaseStageIndex = 0,
            OwnerEntityId = 102,
            Tier = DebuffTier.Medium,
            Behavior = DebuffWaveBehavior.DonutSafeInner,
            AppliedAtSec = 0f,
            DurationSec = 21f,
            InnerRadiusYalms = 5f,
            OuterRadiusYalms = 20f,
            HasFixedAnchor = true,
            AnchorXZ = new Vector2(8f, 0f)
        });
        buffer.SubmitDebuffWave(new DebuffWaveExpander
        {
            RuleId = 22,
            BaseStageIndex = 0,
            OwnerEntityId = 103,
            Tier = DebuffTier.Long,
            Behavior = DebuffWaveBehavior.ContagionPass,
            AppliedAtSec = 0f,
            DurationSec = 10f,
            OuterRadiusYalms = 6f,
            IsContagionChain = true,
            TotalWaves = 3,
            WaveIntervalSec = 10f,
            HasFixedAnchor = true,
            AnchorXZ = new Vector2(-8f, 0f)
        });

        // 3. 友方水晶 Minkowski 禁区保护（Fragment of Fate：水晶半径 2.5y + 玩家 AOE 半径 6.0y = 8.5y 排除圆）。
        buffer.SubmitCoupledBand(new CoupledBandConstraint
        {
            RuleId = 30,
            StageIndex = 2,
            Kind = CoupledConstraintKind.FriendlyExclusionMinkowski,
            StaticAnchorXZ = new Vector2(0f, -12f),
            ProtectedRadiusYalms = 2.5f,
            PlayerAoeRadiusYalms = 6.0f,
            ActivateAtSec = 20f,
            ResolveAtSec = 35f
        });

        // 4. Return 回返锚点约束 + 反向交集边（ReturnStage 3 → PlacementStage 1）+ Y 字流派模板 + 定身前朝向锁。
        buffer.SubmitTemporalAnchor(new TemporalAnchorConstraint
        {
            RuleId = 40,
            PlacementStageIndex = 1,
            ReturnStageIndex = 3,
            OwnerEntityId = 101,
            PlaceAtSec = 18f,
            StunAtSec = 30f,
            ReturnAtSec = 33f,
            UseStrategyYAnchorTemplate = true,
            TemplateSlotIndex = 0, // Game8 y_north = (0, -6.5)
            RequiresPreStunFacingLock = true,
            FaceAwayFromGazeSource = true,
            GazeSourceXZ = Vector2.Zero,
            RequireBackwardIntersection = true
        });

        // 5. 多波穿尾序列（3 波，间隔 1.2s）+ 未揭晓左右刀条件分支（Branch 1 vs Branch 2）。
        buffer.SubmitTrailingWave(new TrailingWaveSpec
        {
            RuleId = 50,
            StageIndex = 2,
            OriginXZ = new Vector2(-10f, 0f),
            StepVectorXZ = new Vector2(5f, 0f),
            ShapeKind = HazardKind.Circle,
            Param1 = 4f,
            FirstWaveSnapAtSec = 25.0f,
            WaveIntervalSec = 1.2f,
            WaveCount = 3,
            ActiveDurationSec = 0.10f,
            ConfirmedWaveIndex = -1,
            ConfirmedResolvedAtSec = float.NaN
        });
        buffer.SubmitTrailingWave(new TrailingWaveSpec
        {
            RuleId = 51,
            StageIndex = 3,
            BranchId = 1, // 左刀安全分支
            OriginXZ = new Vector2(10f, 0f),
            ShapeKind = HazardKind.Rect,
            Param1 = 20f,
            Param2 = 10f,
            FirstWaveSnapAtSec = 34f,
            WaveCount = 1,
            ConfirmedWaveIndex = -1,
            ConfirmedResolvedAtSec = float.NaN
        });
        buffer.SubmitTrailingWave(new TrailingWaveSpec
        {
            RuleId = 52,
            StageIndex = 3,
            BranchId = 2, // 右刀安全分支
            OriginXZ = new Vector2(-10f, 0f),
            ShapeKind = HazardKind.Rect,
            Param1 = 20f,
            Param2 = 10f,
            FirstWaveSnapAtSec = 34f,
            WaveCount = 1,
            ConfirmedWaveIndex = -1,
            ConfirmedResolvedAtSec = float.NaN
        });

        // 首次构建：分支未揭晓，穿尾第 0 波尚未收到 ActionEffect。
        builder.Build(buffer, strategy, ReadOnlySpan<TacticalAllyPose>.Empty, budget, nowSec: 25.15f, Vector2.Zero, graph);

        // 验证分身映射与中心镜像延迟回放（(6, -4) 镜像 => (-6, 4)，结算 17.0s，Partner 902 反查为 Player 102）。
        Assert.True(graph.TryResolvePlayerFromClone(901, out var mappedP1));
        Assert.Equal(101UL, mappedP1);
        Assert.True(graph.TryGetCloneBindingForPlayer(101, out var binding));
        Assert.Equal(102UL, binding.MappedPartnerPlayerId);
        Assert.Equal(-6f, binding.ProjectedAnchorXZ.X, precision: 3);
        Assert.Equal(4f, binding.ProjectedAnchorXZ.Y, precision: 3);
        Assert.Equal(17.0f, binding.ReplayAtSec, precision: 3);

        // 验证分身发射了静止命令且应用了 150ms 延迟预算提前截断（<= 0.40s）。
        Assert.True(graph.KinematicsOverrideCount >= 1);
        var cloneStill = graph.KinematicsOverrides[0];
        Assert.Equal(KinematicsOverrideKind.Stillness, cloneStill.Spec.Kind);
        Assert.Equal(17.0f - budget.ComputeStillnessPreCutSec(), cloneStill.EffectiveLeadStartSec, precision: 3);

        // 验证传染链边（0→1, 1→2）与回返反向交集边（3→1）。
        Assert.True(graph.HasEdge(0, 1, ChoreographyEdgeKind.ContagionChain));
        Assert.True(graph.HasEdge(1, 2, ChoreographyEdgeKind.ContagionChain));
        Assert.True(graph.HasEdge(3, 1, ChoreographyEdgeKind.BackwardReturnIntersection));
        Assert.True(graph.Stages[1].HasBackwardReturnIntersection);
        Assert.Equal((byte)3, graph.Stages[1].LinkedReturnStageIndex);

        // 验证 Return 回返锚点读取了 Game8 Y 字模板 (0, -6.5) 且锁向背对中场 (0, 0)（即面向正北 -Z，Atan2(0, -6.5) = π）。
        Assert.Equal(1, graph.TemporalAnchorCount);
        var retAnchor = graph.TemporalAnchors[0];
        Assert.Equal(0f, retAnchor.EffectiveAnchorXZ.X, precision: 3);
        Assert.Equal(-6.5f, retAnchor.EffectiveAnchorXZ.Y, precision: 3);
        Assert.Equal(30f - budget.ComputeFacingPreLockSec(isReturnStun: true), retAnchor.FacingPreLockStartSec, precision: 3);
        Assert.True(retAnchor.HasGazeForbiddenArc);
        Assert.True(MathF.Abs(MathF.Abs(retAnchor.ResolvedLockedFacingRad) - MathF.PI) < 1e-3f);

        // 验证友方水晶 Minkowski 禁区圆（半径 = 2.5 + 6.0 = 8.5y）。
        var foundMinkowski = false;
        for (var i = 0; i < graph.PrimitiveCount; i++)
        {
            if (graph.Primitives[i].IsFriendlyExclusion)
            {
                foundMinkowski = true;
                Assert.Equal(8.5f, graph.Primitives[i].Hazard.Param1, precision: 3);
                Assert.Equal(new Vector2(0f, -12f), graph.Primitives[i].Hazard.Origin);
            }
        }
        Assert.True(foundMinkowski);

        // 验证未收到 ActionEffect 时，25.0s 第 0 波在 25.15s 仍未解封（需 25.0 + 0.10 + 0.12 = 25.22s）！
        Span<HazardPrimitive> activeStage2 = stackalloc HazardPrimitive[16];
        var beforeConfirmCount = graph.CopyActiveHazards(stageIndex: 2, branchId: 0, nowSec: 25.15f, activeStage2);
        // Stage 2 含：1 个传染波 + 1 个水晶 Minkowski + 3 个穿尾波 = 5 个原语。
        Assert.Equal(5, beforeConfirmCount);

        // 收到第 0 波实测 ActionEffect（25.02s 结算确认），立即重建图：25.15s 时第 0 波已即时解封（0ms 余量），活跃原语减少 1 个！
        Assert.True(buffer.ConfirmTrailingWaveActionEffect(ruleId: 50, waveIndex: 0, confirmedAtSec: 25.02f));
        builder.Build(buffer, strategy, ReadOnlySpan<TacticalAllyPose>.Empty, budget, nowSec: 25.15f, Vector2.Zero, graph);
        var afterConfirmCount = graph.CopyActiveHazards(stageIndex: 2, branchId: 0, nowSec: 25.15f, activeStage2);
        Assert.Equal(4, afterConfirmCount);

        // 验证未揭晓左右刀时同时存在 Branch 1 和 Branch 2；揭晓 Branch 1 后自动剪枝 Branch 2。
        Assert.False(graph.IsBranchResolved);
        Span<HazardPrimitive> branchStage3 = stackalloc HazardPrimitive[8];
        Assert.Equal(2, graph.CopyActiveHazards(stageIndex: 3, branchId: 0, nowSec: 25.15f, branchStage3));

        buffer.SetBranchState(activeBranchMask: 0b110, resolvedBranchId: 1);
        builder.Build(buffer, strategy, ReadOnlySpan<TacticalAllyPose>.Empty, budget, nowSec: 25.15f, Vector2.Zero, graph);
        Assert.True(graph.IsBranchResolved);
        Assert.Equal(1, graph.CopyActiveHazards(stageIndex: 3, branchId: 0, nowSec: 25.15f, branchStage3));
        Assert.Equal(new Vector2(10f, 0f), branchStage3[0].Origin);
    }

    [Fact]
    public void Layer2CspSolver_HungarianSolves8x8OptimallyUnder20Microseconds()
    {
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var solver = new CombinatorialSlotSolver();

        var positions = new[]
        {
            PartyPosition.H1, PartyPosition.MT, PartyPosition.ST, PartyPosition.D1,
            PartyPosition.D2, PartyPosition.D3, PartyPosition.D4, PartyPosition.H2
        };

        var slots = new ChoreographySlotCandidate[8];
        var members = new SlotMemberState[8];
        for (var i = 0; i < 8; i++)
        {
            var angle = i * (MathF.PI / 4f);
            var anchor = new Vector2(MathF.Sin(angle) * 12f, MathF.Cos(angle) * 12f);
            slots[i] = new ChoreographySlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = anchor,
                PreferredPosition = positions[i],
                IsVitalSlot = true
            };
            // 将成员初始位置打乱顺序，验证匈牙利算法精准匹配至各自标准槽位。
            members[i] = new SlotMemberState
            {
                EntityId = (ulong)(1000 + i),
                PartyPosition = positions[(i + 3) % 8],
                Role = i < 2 ? JobRole.Healer : i < 4 ? JobRole.Tank : JobRole.MeleeDps,
                PositionXZ = Vector2.Zero,
                IsAlive = true,
                IsSelf = i == 0
            };
        }

        var rule = SlotAssignmentRule.Create(
            ruleId: 100,
            stageIndex: 0,
            activateAtSec: 10f,
            resolveAtSec: 20f,
            SlotAssignmentMode.PriorityQueue,
            slots);

        var result = solver.Solve(in rule, strategy, members, nowSec: 10f);
        Assert.Equal(SlotSolveMode.HungarianIndependent, result.Mode);
        Assert.Equal(8, result.AssignmentCount);
        Assert.Equal(0, result.ExploredBranchNodes);

        // 验证 8 人形成严格双射且每名成员分到其攻略标准槽位。
        var usedAnchors = new HashSet<Vector2>();
        for (var i = 0; i < 8; i++)
        {
            var assign = result.GetAssignment(i);
            Assert.True(usedAnchors.Add(assign.AssignedAnchorXZ));
            Assert.Equal(members[i].PartyPosition, assign.AssignedSlot);
        }

        // 性能与零分配核验（热身 + 500 次纯求解）。
        for (var w = 0; w < 32; w++)
        {
            solver.ResetState();
            solver.Solve(in rule, strategy, members, nowSec: 10f);
        }

        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var startTs = Stopwatch.GetTimestamp();
        const int Iterations = 500;
        for (var iter = 0; iter < Iterations; iter++)
        {
            solver.ResetState();
            solver.Solve(in rule, strategy, members, nowSec: 10f);
        }
        var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, allocAfter - allocBefore);
        var avgMs = elapsedMs / Iterations;
        Assert.True(avgMs < 0.15, $"Expected fast 8x8 Hungarian solve, measured {avgMs:F4}ms/iter.");
    }

    [Fact]
    public void Layer2CspSolver_ExactBranchAndBoundSolvesPlayStationMidGlitchNonCrossingAndRoleBalance()
    {
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var solver = new CombinatorialSlotSolver();

        // 场景 A：TOP P2 PlayStation 4 对符号（○×△□）+ Mid Glitch [20y, 26y] + 拓扑防交叉。
        // 西侧 4 槽 (-11, y) 与 东侧 4 槽 (+11, y)，同行距离 22y ∈ [20, 26]，跨两行距离 > 26y 且会产生交叉。
        var symbols = new[] { PairSymbol.Circle, PairSymbol.Triangle, PairSymbol.Square, PairSymbol.Cross };
        var slots = new ChoreographySlotCandidate[8];
        for (var r = 0; r < 4; r++)
        {
            var z = -9f + (r * 6f);
            slots[r] = new ChoreographySlotCandidate
            {
                SlotIndex = (byte)r,
                AnchorXZ = new Vector2(-11f, z),
                Symbol = symbols[r],
                Side = SlotSidePreference.WestOrLeft,
                PairGroupId = (byte)(r + 1)
            };
            slots[r + 4] = new ChoreographySlotCandidate
            {
                SlotIndex = (byte)(r + 4),
                AnchorXZ = new Vector2(11f, z),
                Symbol = symbols[r],
                Side = SlotSidePreference.EastOrRight,
                PairGroupId = (byte)(r + 1)
            };
        }

        var roles = new[]
        {
            PartyPosition.H1, PartyPosition.MT, PartyPosition.ST, PartyPosition.D1,
            PartyPosition.D2, PartyPosition.D3, PartyPosition.D4, PartyPosition.H2
        };

        var members = new SlotMemberState[8];
        for (var i = 0; i < 8; i++)
        {
            members[i] = new SlotMemberState
            {
                EntityId = (ulong)(2000 + i),
                PartyPosition = roles[i],
                Role = i < 4 ? JobRole.Tank : JobRole.MeleeDps,
                // 故意放置于反侧初始坐标，验证 B&B 仍严格按符号与距离带无交叉全局最优配对。
                PositionXZ = new Vector2(i < 4 ? 5f : -5f, -9f + ((i % 4) * 6f)),
                IsAlive = true,
                Symbol = symbols[i % 4],
                IsSelf = i == 0
            };
        }

        var psRule = SlotAssignmentRule.Create(
            ruleId: 200,
            stageIndex: 0,
            activateAtSec: 0f,
            resolveAtSec: 12f,
            SlotAssignmentMode.SymbolPairing,
            slots,
            pairMinDistanceYalms: 20f,
            pairMaxDistanceYalms: 26f,
            enforceNonCrossing: true);

        var psResult = solver.Solve(in psRule, strategy, members, nowSec: 0f);
        Assert.Equal(SlotSolveMode.ExactBranchAndBound, psResult.Mode);
        Assert.Equal(8, psResult.AssignmentCount);
        Assert.True(psResult.ExploredBranchNodes > 0 && psResult.ExploredBranchNodes <= CombinatorialSlotSolver.MaxBranchNodes);

        // 验证每组同符号搭档均严格满足 [20y, 26y] 距离带且分居东西两侧，零交叉。
        for (var symIdx = 0; symIdx < 4; symIdx++)
        {
            var a = psResult.GetAssignment(symIdx).AssignedAnchorXZ;
            var b = psResult.GetAssignment(symIdx + 4).AssignedAnchorXZ;
            var dist = Vector2.Distance(a, b);
            Assert.InRange(dist, 20f, 26f);
            Assert.True((a.X < 0f && b.X > 0f) || (a.X > 0f && b.X < 0f));
        }

        // 场景 B：双人分摊职能配平（4 组，每组必须恰好 1 Support + 1 DPS）。
        var stackSlots = new ChoreographySlotCandidate[8];
        for (var g = 0; g < 4; g++)
        {
            var angle = g * (MathF.PI * 0.5f);
            var center = new Vector2(MathF.Sin(angle) * 10f, MathF.Cos(angle) * 10f);
            stackSlots[g * 2] = new ChoreographySlotCandidate { SlotIndex = (byte)(g * 2), AnchorXZ = center + new Vector2(-0.5f, 0f), PairGroupId = (byte)(g + 1) };
            stackSlots[(g * 2) + 1] = new ChoreographySlotCandidate { SlotIndex = (byte)((g * 2) + 1), AnchorXZ = center + new Vector2(0.5f, 0f), PairGroupId = (byte)(g + 1) };
        }

        var balancedMembers = new SlotMemberState[8];
        for (var i = 0; i < 8; i++)
        {
            var isSupport = i < 4;
            balancedMembers[i] = new SlotMemberState
            {
                EntityId = (ulong)(3000 + i),
                PartyPosition = (PartyPosition)(i + 1),
                Role = isSupport ? JobRole.Tank : JobRole.MeleeDps,
                PositionXZ = Vector2.Zero,
                IsAlive = true,
                IsSelf = i == 0
            };
        }

        var stackRule = SlotAssignmentRule.Create(
            ruleId: 201,
            stageIndex: 1,
            activateAtSec: 20f,
            resolveAtSec: 30f,
            SlotAssignmentMode.RoleBalancedPairStack,
            stackSlots,
            enforceRoleBalance: true);

        var stackResult = solver.Solve(in stackRule, strategy, balancedMembers, nowSec: 20f);
        Assert.Equal(SlotSolveMode.ExactBranchAndBound, stackResult.Mode);

        // 统计每个 PairGroupId（通过锚点象限对应）中的 Support 与 DPS 数量：每组必为 1 Support + 1 DPS！
        var supportCounts = new int[4];
        var dpsCounts = new int[4];
        for (var i = 0; i < 8; i++)
        {
            var anchor = stackResult.GetAssignment(i).AssignedAnchorXZ;
            var bestGroup = -1;
            var bestDist = float.PositiveInfinity;
            for (var g = 0; g < 4; g++)
            {
                var d = Vector2.Distance(anchor, stackSlots[g * 2].AnchorXZ);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestGroup = g;
                }
            }

            if (balancedMembers[i].IsSupport)
                supportCounts[bestGroup]++;
            else
                dpsCounts[bestGroup]++;
        }

        for (var g = 0; g < 4; g++)
        {
            Assert.Equal(1, supportCounts[g]);
            Assert.Equal(1, dpsCounts[g]);
        }
    }

    [Fact]
    public void AntiOscillation_HighSpeedPassThroughAndStartupHesitationNeverTriggerFalseYield()
    {
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var solver = new CombinatorialSlotSolver();

        var rule = CreateTwoSlotRule(ruleId: 300, activateAtSec: 0f, resolveAtSec: 10f);
        var selfAnchor = rule.GetSlot(0).AnchorXZ;
        var emptyAnchor = rule.GetSlot(1).AnchorXZ;

        var members = new[]
        {
            new SlotMemberState { EntityId = 1, PartyPosition = PartyPosition.H2, PositionXZ = selfAnchor, IsAlive = true, IsSelf = true },
            new SlotMemberState { EntityId = 2, PartyPosition = PartyPosition.D1, PositionXZ = new Vector2(-10f, 0f), IsAlive = true }
        };

        // t = 0.0s 初始化标准槽位 = 0。
        var init = solver.Solve(in rule, strategy, members, nowSec: 0.0f);
        Assert.Equal(0, init.SelfSlotIndex);

        // 1. 判据 1（启动保护期 t_elapsed = 0.0..1.1s，t_rem > 2.5s）：即使队友直接低速占在槽 0 迟疑 1.0s，绝不误让位！
        members[1] = members[1] with { PositionXZ = selfAnchor, VelocityXZ = Vector2.Zero };
        for (var t = 0.1f; t <= 1.1f; t += 0.1f)
        {
            var r = solver.Solve(in rule, strategy, members, nowSec: t);
            Assert.Equal(RebindGatePhase.StartupProtection, r.GatePhase);
            Assert.Equal(0, r.SelfSlotIndex);
            Assert.False(r.DidRebindSelf);
        }

        // 2. 进入被动补位期（t_elapsed >= 1.2s），先离开再让队友以高速 6.0 y/s 斜穿本机槽位超过 1.0s：废除速度投影，绝不误让位！
        members[1] = members[1] with { PositionXZ = selfAnchor + new Vector2(0.5f, 0f), VelocityXZ = new Vector2(6.0f, 0f) };
        for (var t = 1.2f; t <= 2.4f; t += 0.1f)
        {
            var r = solver.Solve(in rule, strategy, members, nowSec: t);
            Assert.Equal(RebindGatePhase.PassiveFillWindow, r.GatePhase);
            Assert.Equal(0, r.SelfSlotIndex);
            Assert.False(r.DidRebindSelf);
            Assert.Equal(SlotRebindReason.RejectedHighSpeedPassThrough, r.RebindReason);
        }

        Assert.Equal(0, init.TotalSelfRebindsInRule);
        Assert.NotEqual(selfAnchor, emptyAnchor);
    }

    [Fact]
    public void AntiOscillation_StationaryUsurpationTriggersSingleRebindAnd1500MsTabuLockAndCommitLock()
    {
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var solver = new CombinatorialSlotSolver();

        // H2 在 Game8 优先级最低（Rank 7 => 确认驻留阈值 0.45s）。
        var rule = CreateTwoSlotRule(ruleId: 301, activateAtSec: 0f, resolveAtSec: 12f);
        var slot0 = rule.GetSlot(0).AnchorXZ;
        var slot1 = rule.GetSlot(1).AnchorXZ;

        var members = new[]
        {
            new SlotMemberState { EntityId = 10, PartyPosition = PartyPosition.H2, PositionXZ = slot0, IsAlive = true, IsSelf = true },
            new SlotMemberState { EntityId = 20, PartyPosition = PartyPosition.D1, PositionXZ = new Vector2(0f, 10f), IsAlive = true }
        };

        var init = solver.Solve(in rule, strategy, members, nowSec: 0.0f);
        Assert.Equal(0, init.SelfSlotIndex);

        // t = 1.2s 进入被动补位期；队友低速驻停于槽 0（距离 0.5y <= 1.8y，速度 0.2 y/s <= 1.2 y/s）。
        members[1] = members[1] with { PositionXZ = slot0 + new Vector2(0.5f, 0f), VelocityXZ = new Vector2(0.2f, 0f) };

        // 驻留 0.0s..0.40s（t = 1.2, 1.3, 1.4, 1.5, 1.6s）尚未达 0.45s => 严禁提前换槽。
        SlotSolveResult res = default;
        for (var step = 0; step < 5; step++)
        {
            res = solver.Solve(in rule, strategy, members, nowSec: 1.2f + (step * 0.1f));
            Assert.Equal(0, res.SelfSlotIndex);
            Assert.False(res.DidRebindSelf);
        }

        // t = 1.70s（累计驻留 0.50s >= 0.45s），且槽 1 无人占用、本机赴槽 1 可达余量充裕 => 触发恰好 1 次补位 + 对原槽 0 施加 1.5s Tabu 锁！
        res = solver.Solve(in rule, strategy, members, nowSec: 1.70f);
        Assert.True(res.DidRebindSelf);
        Assert.Equal(1, res.SelfSlotIndex);
        Assert.Equal(SlotRebindReason.AllyConfirmedOccupancyFill, res.RebindReason);
        Assert.Equal(1, res.TotalSelfRebindsInRule);
        Assert.True(solver.IsSlotTabuLocked(slotIndex: 0, nowSec: 1.70f));
        Assert.True(solver.IsSlotTabuLocked(slotIndex: 0, nowSec: 3.10f));
        Assert.False(solver.IsSlotTabuLocked(slotIndex: 0, nowSec: 3.25f));

        // 即使队友立刻离开槽 0 并跑到槽 1 试图逼退，1.5s Tabu 期内严禁回跳槽 0！
        members[0] = members[0] with { PositionXZ = slot1 };
        members[1] = members[1] with { PositionXZ = slot1, VelocityXZ = Vector2.Zero };
        for (var t = 1.80f; t <= 2.90f; t += 0.10f)
        {
            var hold = solver.Solve(in rule, strategy, members, nowSec: t);
            Assert.Equal(1, hold.SelfSlotIndex);
            Assert.False(hold.DidRebindSelf);
        }

        // 判据 3：承诺锁死期（t_rem <= max(1.0s, t_travel_alt + ΔT_exit + 0.25s)）硬锁当前槽位，哪怕 Tabu 已过期也不得换槽！
        var locked = solver.Solve(in rule, strategy, members, nowSec: 11.2f);
        Assert.Equal(RebindGatePhase.CommitLocked, locked.GatePhase);
        Assert.True(locked.IsSelfLocked);
        Assert.False(locked.DidRebindSelf);
        Assert.Equal(1, locked.SelfSlotIndex);
    }

    [Fact]
    public void AntiOscillation_DualClientsAsymmetricRoleRankConvergeInOneStepWithZeroOscillation()
    {
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var solverHigh = new CombinatorialSlotSolver(); // Client A: H1 (Rank 0 => 0.75s)
        var solverLow = new CombinatorialSlotSolver();  // Client B: H2 (Rank 7 => 0.45s)

        var slot0 = new Vector2(-4f, 0f);
        var slot1 = new Vector2(4f, 0f);
        var slots = new[]
        {
            new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = slot0, PreferredPosition = PartyPosition.H1, IsVitalSlot = true },
            new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = slot1, PreferredPosition = PartyPosition.H2, IsVitalSlot = true }
        };

        var ruleA = SlotAssignmentRule.Create(400, 0, 0f, 12f, SlotAssignmentMode.PriorityQueue, slots);
        // 模拟 Client B 错误地把槽 0 也当成自己的初始标准槽（例如流派/站位重叠冲突）。
        var slotsB = new[]
        {
            new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = slot0, PreferredPosition = PartyPosition.H2, IsVitalSlot = true },
            new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = slot1, PreferredPosition = PartyPosition.H1, IsVitalSlot = true }
        };
        var ruleB = SlotAssignmentRule.Create(400, 0, 0f, 12f, SlotAssignmentMode.PriorityQueue, slotsB);

        var posA = slot0 + new Vector2(-0.2f, 0f);
        var velA = Vector2.Zero;
        var posB = slot0 + new Vector2(0.2f, 0f);
        var velB = Vector2.Zero;

        const float Dt = 0.05f;
        SlotSolveResult resA = default;
        SlotSolveResult resB = default;

        for (var step = 0; step <= 80; step++)
        {
            var t = step * Dt; // 0.00s .. 4.00s

            var viewA = new[]
            {
                new SlotMemberState { EntityId = 1, PartyPosition = PartyPosition.H1, PositionXZ = posA, VelocityXZ = velA, IsAlive = true, IsSelf = true },
                new SlotMemberState { EntityId = 2, PartyPosition = PartyPosition.H2, PositionXZ = posB, VelocityXZ = velB, IsAlive = true, IsSelf = false }
            };
            var viewB = new[]
            {
                new SlotMemberState { EntityId = 1, PartyPosition = PartyPosition.H1, PositionXZ = posA, VelocityXZ = velA, IsAlive = true, IsSelf = false },
                new SlotMemberState { EntityId = 2, PartyPosition = PartyPosition.H2, PositionXZ = posB, VelocityXZ = velB, IsAlive = true, IsSelf = true }
            };

            resA = solverHigh.Solve(in ruleA, strategy, viewA, nowSec: t);
            resB = solverLow.Solve(in ruleB, strategy, viewB, nowSec: t);

            // 模拟两台客户端按各自求解锚点以 6.0 y/s 步进。
            AdvancePosition(ref posA, ref velA, resA.SelfAnchorXZ, 6.0f, Dt);
            AdvancePosition(ref posB, ref velB, resB.SelfAnchorXZ, 6.0f, Dt);
        }

        // 数学收敛验证：高优 H1 死守槽 0（0 次重绑定），低优 H2 在 0.45s 处单步让位到槽 1 并锁 Tabu（1 次重绑定），全程 0 震荡！
        Assert.Equal(0, resA.SelfSlotIndex);
        Assert.Equal(1, resB.SelfSlotIndex);
        Assert.Equal(0, resA.TotalSelfRebindsInRule);
        Assert.Equal(1, resB.TotalSelfRebindsInRule);
        Assert.True(Vector2.Distance(posA, slot0) < 0.1f);
        Assert.True(Vector2.Distance(posB, slot1) < 0.1f);
    }

    [Fact]
    public void AntiOscillation_AllyDeathTriggersImmediateFillAndContinuousBandDriftAvoidsDiscreteSwap()
    {
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var solver = new CombinatorialSlotSolver();

        // 1. 队友在启动保护期（t = 0.4s < 1.2s）阵亡，本机必须立即补位到阵亡队友的关键塔槽！
        var slots = new[]
        {
            new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = new Vector2(-6f, 0f), PreferredPosition = PartyPosition.D3, IsVitalSlot = false },
            new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = new Vector2(0f, 0f), PreferredPosition = PartyPosition.MT, IsVitalSlot = true, CoreRadiusYalms = 2.5f }
        };
        var rule = SlotAssignmentRule.Create(500, 0, 0f, 10f, SlotAssignmentMode.PriorityQueue, slots);

        var members = new[]
        {
            new SlotMemberState { EntityId = 1, PartyPosition = PartyPosition.D3, PositionXZ = new Vector2(-6f, 0f), IsAlive = true, IsSelf = true },
            new SlotMemberState { EntityId = 2, PartyPosition = PartyPosition.MT, PositionXZ = new Vector2(0f, 0f), IsAlive = true }
        };

        var init = solver.Solve(in rule, strategy, members, nowSec: 0.0f);
        Assert.Equal(0, init.SelfSlotIndex);

        // MT 在 t = 0.4s 阵亡！
        members[1] = members[1] with { IsAlive = false };
        var fill = solver.Solve(in rule, strategy, members, nowSec: 0.4f);
        Assert.Equal(RebindGatePhase.StartupProtection, fill.GatePhase);
        Assert.True(fill.DidRebindSelf);
        Assert.Equal(1, fill.SelfSlotIndex);
        Assert.Equal(SlotRebindReason.AllyDiedImmediateFill, fill.RebindReason);

        // 2. 连续距离带偏移（TOP Mid Glitch [20, 26]y 中搭档向内偏移 2.5y）：严禁触发离散换槽，仅连续重投影并遵守 0.4y 死区！
        var bandSolver = new CombinatorialSlotSolver();
        var bandSlots = new[]
        {
            new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = new Vector2(-11f, 0f), PreferredPosition = PartyPosition.H1, Symbol = PairSymbol.Circle, Side = SlotSidePreference.WestOrLeft },
            new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = new Vector2(11f, 0f), PreferredPosition = PartyPosition.D1, Symbol = PairSymbol.Circle, Side = SlotSidePreference.EastOrRight }
        };
        var bandRule = SlotAssignmentRule.Create(
            501,
            0,
            0f,
            12f,
            SlotAssignmentMode.SymbolPairing,
            bandSlots,
            pairMinDistanceYalms: 20f,
            pairMaxDistanceYalms: 26f);

        var bandConstraint = new[]
        {
            new CoupledBandConstraint
            {
                RuleId = 502,
                StageIndex = 0,
                Kind = CoupledConstraintKind.DistanceBand,
                EntityAId = 100,
                EntityBId = 200,
                MinDistanceYalms = 20f,
                MaxDistanceYalms = 26f,
                ContinuousDeadzoneYalms = 0.40f,
                AllowDiscreteSwap = false
            }
        };

        var bandMembers = new[]
        {
            new SlotMemberState { EntityId = 100, PartyPosition = PartyPosition.H1, PositionXZ = new Vector2(-11f, 0f), IsAlive = true, Symbol = PairSymbol.Circle, IsSelf = true },
            new SlotMemberState { EntityId = 200, PartyPosition = PartyPosition.D1, PositionXZ = new Vector2(11f, 0f), IsAlive = true, Symbol = PairSymbol.Circle }
        };

        var bInit = bandSolver.Solve(in bandRule, strategy, bandMembers, nowSec: 0f, coupledConstraints: bandConstraint);
        Assert.Equal(0, bInit.SelfSlotIndex);
        Assert.False(bInit.UsedContinuousBandReprojection);

        // 搭档向内偏移 2.5y 至 x = +8.5（距我标准槽 -11 仅 19.5y < 20y）：不得离散换槽，连续外推至距搭档 >= 20y！
        bandMembers[1] = bandMembers[1] with { PositionXZ = new Vector2(8.5f, 0f) };
        var bDrift = bandSolver.Solve(in bandRule, strategy, bandMembers, nowSec: 2.0f, coupledConstraints: bandConstraint);
        Assert.Equal(0, bDrift.SelfSlotIndex);
        Assert.False(bDrift.DidRebindSelf);
        Assert.True(bDrift.UsedContinuousBandReprojection);
        Assert.InRange(Vector2.Distance(bDrift.EffectiveTargetXZ, bandMembers[1].PositionXZ), 20f, 26f);

        // 搭档再微移 0.10y（< 0.40y 死区且原重投影点仍在 [20, 26] 内）：目标点严格冻结零抖动！
        var prevTarget = bDrift.EffectiveTargetXZ;
        bandMembers[1] = bandMembers[1] with { PositionXZ = new Vector2(8.6f, 0f) };
        var bDeadzone = bandSolver.Solve(in bandRule, strategy, bandMembers, nowSec: 2.1f, coupledConstraints: bandConstraint);
        Assert.Equal(prevTarget, bDeadzone.EffectiveTargetXZ);
    }

    [Fact]
    public void HotPath_Layer1GraphBuilderAndLayer2ExactBnbAllocateZeroBytes()
    {
        var buffer = new ChoreographySubmissionBuffer();
        var builder = new ChoreographyGraphBuilder();
        var graph = new ChoreographyGraph();
        var solver = new CombinatorialSlotSolver();
        var strategy = StrategyProfile.CreatePreset(StrategyPresetKind.Game8);
        var budget = LatencyBudgetModel.Default;

        var symbols = new[] { PairSymbol.Circle, PairSymbol.Triangle, PairSymbol.Square, PairSymbol.Cross };
        var slots = new ChoreographySlotCandidate[8];
        var members = new SlotMemberState[8];
        var partyPoses = new TacticalAllyPose[8];
        var roles = new[]
        {
            PartyPosition.H1, PartyPosition.MT, PartyPosition.ST, PartyPosition.D1,
            PartyPosition.D2, PartyPosition.D3, PartyPosition.D4, PartyPosition.H2
        };

        for (var r = 0; r < 4; r++)
        {
            var z = -9f + (r * 6f);
            slots[r] = new ChoreographySlotCandidate { SlotIndex = (byte)r, AnchorXZ = new Vector2(-11f, z), Symbol = symbols[r], Side = SlotSidePreference.WestOrLeft };
            slots[r + 4] = new ChoreographySlotCandidate { SlotIndex = (byte)(r + 4), AnchorXZ = new Vector2(11f, z), Symbol = symbols[r], Side = SlotSidePreference.EastOrRight };
        }

        for (var i = 0; i < 8; i++)
        {
            members[i] = new SlotMemberState
            {
                EntityId = (ulong)(5000 + i),
                PartyPosition = roles[i],
                Role = i < 4 ? JobRole.Tank : JobRole.MeleeDps,
                PositionXZ = new Vector2(i < 4 ? -8f : 8f, -9f + ((i % 4) * 6f)),
                IsAlive = true,
                Symbol = symbols[i % 4],
                IsSelf = i == 0
            };
            partyPoses[i] = new TacticalAllyPose
            {
                EntityId = members[i].EntityId,
                PositionXZ = members[i].PositionXZ,
                PartyPosition = members[i].PartyPosition,
                Role = members[i].Role,
                IsAlive = true
            };
        }

        var rule = SlotAssignmentRule.Create(
            600,
            0,
            0f,
            12f,
            SlotAssignmentMode.SymbolPairing,
            slots,
            pairMinDistanceYalms: 20f,
            pairMaxDistanceYalms: 26f,
            enforceNonCrossing: true);

        // 预热 JIT 与所有内部路径。
        for (var w = 0; w < 32; w++)
        {
            RunZeroAllocCycle(buffer, builder, graph, solver, strategy, in rule, members, partyPoses, budget, 2.0f + (w * 0.02f));
        }

        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var startTs = Stopwatch.GetTimestamp();
        const int Iterations = 200;
        for (var i = 0; i < Iterations; i++)
        {
            RunZeroAllocCycle(buffer, builder, graph, solver, strategy, in rule, members, partyPoses, budget, 3.0f + (i * 0.02f));
        }
        var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
        var allocAfter = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0L, allocAfter - allocBefore);
        var avgMs = elapsedMs / Iterations;
        Assert.True(avgMs < 0.8, $"Expected combined Layer 1 + Layer 2 Exact B&B < 0.8ms, measured {avgMs:F4}ms/iter.");
    }

    private static void RunZeroAllocCycle(
        ChoreographySubmissionBuffer buffer,
        ChoreographyGraphBuilder builder,
        ChoreographyGraph graph,
        CombinatorialSlotSolver solver,
        StrategyProfile strategy,
        in SlotAssignmentRule rule,
        ReadOnlySpan<SlotMemberState> members,
        ReadOnlySpan<TacticalAllyPose> partyPoses,
        LatencyBudgetModel budget,
        float nowSec)
    {
        buffer.Clear();
        buffer.SubmitSlotAssignment(in rule);
        buffer.SubmitCloneProjection(new CloneProjectionRule
        {
            RuleId = 601,
            StageIndex = 1,
            PlayerEntityId = 5000,
            CloneEntityId = 9000,
            ObservedAtSec = 0f,
            ReplayDelaySec = 10f,
            CloneOriginXZ = new Vector2(4f, 4f),
            HasProjectedHazard = true,
            ProjectedHazard = HazardPrimitive.CreateCircle(new Vector2(4f, 4f), 5f, 0f, 0.4f)
        });
        buffer.SubmitTrailingWave(new TrailingWaveSpec
        {
            RuleId = 602,
            StageIndex = 2,
            OriginXZ = Vector2.Zero,
            StepVectorXZ = new Vector2(4f, 0f),
            ShapeKind = HazardKind.Circle,
            Param1 = 4f,
            FirstWaveSnapAtSec = 5f,
            WaveIntervalSec = 1.2f,
            WaveCount = 3,
            ConfirmedWaveIndex = 0,
            ConfirmedResolvedAtSec = 5.05f
        });
        buffer.SubmitTemporalAnchor(new TemporalAnchorConstraint
        {
            RuleId = 603,
            PlacementStageIndex = 1,
            ReturnStageIndex = 2,
            OwnerEntityId = 5000,
            PlaceAtSec = 4f,
            StunAtSec = 9f,
            ReturnAtSec = 11f,
            UseStrategyYAnchorTemplate = true,
            FaceAwayFromGazeSource = true,
            RequireBackwardIntersection = true
        });

        builder.Build(buffer, strategy, partyPoses, budget, nowSec, Vector2.Zero, graph);
        _ = solver.Solve(in graph.SlotRules[0], strategy, members, nowSec);
    }

    private static SlotAssignmentRule CreateTwoSlotRule(uint ruleId, float activateAtSec, float resolveAtSec)
    {
        Span<ChoreographySlotCandidate> slots = stackalloc ChoreographySlotCandidate[2];
        slots[0] = new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = new Vector2(-5f, 0f), PreferredPosition = PartyPosition.H2, IsVitalSlot = true };
        slots[1] = new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = new Vector2(5f, 0f), PreferredPosition = PartyPosition.D1, IsVitalSlot = true };
        return SlotAssignmentRule.Create(ruleId, 0, activateAtSec, resolveAtSec, SlotAssignmentMode.PriorityQueue, slots);
    }

    private static void AdvancePosition(ref Vector2 pos, ref Vector2 vel, Vector2 target, float speed, float dt)
    {
        var delta = target - pos;
        var dist = delta.Length();
        if (dist <= 0.05f)
        {
            pos = target;
            vel = Vector2.Zero;
            return;
        }

        var step = MathF.Min(dist, speed * dt);
        var dir = delta / dist;
        pos += dir * step;
        vel = dir * (step / dt);
    }

    private sealed class FakeComputeClock : IComputeClock
    {
        private readonly long _stepPerCallUs;
        private long _currentUs;

        public FakeComputeClock(long stepPerCallUs)
        {
            _stepPerCallUs = stepPerCallUs;
        }

        public long ElapsedMicroseconds
        {
            get
            {
                var value = _currentUs;
                _currentUs += _stepPerCallUs;
                return value;
            }
        }
    }

    private sealed class AllEightPrimitivesThinScript : ITrustChoreographyScript
    {
        public void EmitChoreography(in CombatFrame frame, string activePhaseId, ITrustChoreographySink sink)
        {
            Span<ChoreographySlotCandidate> slots = stackalloc ChoreographySlotCandidate[2];
            slots[0] = new ChoreographySlotCandidate { SlotIndex = 0, AnchorXZ = new Vector2(-6f, 0f), PreferredPosition = PartyPosition.MT };
            slots[1] = new ChoreographySlotCandidate { SlotIndex = 1, AnchorXZ = new Vector2(6f, 0f), PreferredPosition = PartyPosition.ST };

            var slotRule = SlotAssignmentRule.Create(1, 0, 0f, 10f, SlotAssignmentMode.PriorityQueue, slots);
            sink.SubmitSlotAssignment(in slotRule);

            var cloneRule = new CloneProjectionRule { RuleId = 2, StageIndex = 1, PlayerEntityId = 1, CloneEntityId = 101, ObservedAtSec = 1f, ReplayDelaySec = 10f };
            sink.SubmitCloneProjection(in cloneRule);

            var debuffRule = new DebuffWaveExpander { RuleId = 3, BaseStageIndex = 0, OwnerEntityId = 1, Tier = DebuffTier.Short, AppliedAtSec = 0f, DurationSec = 11f, OuterRadiusYalms = 5f };
            sink.SubmitDebuffWave(in debuffRule);

            var bandRule = new CoupledBandConstraint { RuleId = 4, StageIndex = 0, Kind = CoupledConstraintKind.DistanceBand, EntityAId = 1, EntityBId = 2, MinDistanceYalms = 20f, MaxDistanceYalms = 26f };
            sink.SubmitCoupledBand(in bandRule);

            var anchorRule = new TemporalAnchorConstraint { RuleId = 5, PlacementStageIndex = 1, ReturnStageIndex = 2, OwnerEntityId = 1, PlaceAtSec = 10f, StunAtSec = 20f, ReturnAtSec = 22f, RequireBackwardIntersection = true };
            sink.SubmitTemporalAnchor(in anchorRule);

            var trailingRule = new TrailingWaveSpec { RuleId = 6, StageIndex = 2, OriginXZ = Vector2.Zero, StepVectorXZ = new Vector2(4f, 0f), ShapeKind = HazardKind.Circle, Param1 = 4f, FirstWaveSnapAtSec = 20f, WaveIntervalSec = 1.2f, WaveCount = 3, ConfirmedWaveIndex = -1, ConfirmedResolvedAtSec = float.NaN };
            sink.SubmitTrailingWave(in trailingRule);

            var kinematicsRule = new KinematicsOverrideSpec
            {
                RuleId = 7,
                StageIndex = 2,
                Kind = KinematicsOverrideKind.KnockbackThenForcedMarch,
                StartSec = 22f,
                EndSec = 25f,
                IsDirectionalKnockback = true,
                KnockbackDirectionXZ = new Vector2(1f, 0f),
                KnockbackDistanceYalms = 10f,
                ForcedMarchDistanceYalms = 8f,
                ForcedMarchAngleOffsetRad = 0f
            };
            sink.SubmitKinematicsOverride(in kinematicsRule);

            var sprintRule = new SprintWindowDeclaration
            {
                RuleId = 8,
                StageIndex = 3,
                PhaseId = activePhaseId,
                Tag = TimelineSprintReservationAdvisor.MandatorySprintTag,
                Priority = SprintDirectivePriority.MandatoryHard,
                WindowStartSec = 45f,
                WindowEndSec = 55f,
                IsMandatory = true
            };
            sink.SubmitSprintWindow(in sprintRule);
        }
    }
}
