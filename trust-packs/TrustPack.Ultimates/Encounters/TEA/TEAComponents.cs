using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.TrustPacks.Ultimates;

/// <summary>
/// P4 未来观测跨帧 Player ↔ Clone 映射追踪器（<see cref="KeepOnPhaseChange"/> 为 true）：
/// 监听 <c>TetherId.FateProjection (98)</c> 与 <c>Oid.FateProjection (0x2C56)</c>，
/// 将 8 位玩家与分身实体 ID 双向写入 <see cref="EncounterBlackboard"/> 与雷达标注，零堆分配。
/// </summary>
internal sealed class TeaFateProjectionTracker : EncounterComponent
{
    private static readonly string[] CloneRadarLabels =
    [
        "CLONE-1", "CLONE-2", "CLONE-3", "CLONE-4",
        "CLONE-5", "CLONE-6", "CLONE-7", "CLONE-8"
    ];

    private readonly ulong[] _playerBySlot = new ulong[8];
    private readonly ulong[] _cloneBySlot = new ulong[8];

    /// <summary>构造未来观测分身映射追踪器。</summary>
    public TeaFateProjectionTracker(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override bool KeepOnPhaseChange => true;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_playerBySlot, 0, 8);
        Array.Clear(_cloneBySlot, 0, 8);
    }

    /// <summary>根据分身实体 ID 查找所属玩家小队槽位（0..7，未找到返回 -1）。</summary>
    public int FindOwnerSlot(ulong cloneEntityId)
    {
        if (cloneEntityId == 0UL)
            return -1;

        for (var i = 0; i < 8; i++)
        {
            if (_cloneBySlot[i] == cloneEntityId)
                return i;
        }
        return -1;
    }

    /// <summary>获取指定小队槽位对应的玩家实体 ID。</summary>
    public ulong GetOwnerPlayerId(int slot) => (uint)slot < 8u ? _playerBySlot[slot] : 0UL;

    /// <summary>获取指定小队槽位对应的分身实体 ID。</summary>
    public ulong GetCloneId(int slot) => (uint)slot < 8u ? _cloneBySlot[slot] : 0UL;

    /// <inheritdoc />
    public override void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec)
    {
        if (tether.TetherId != (uint)TEAModule.TetherId.FateProjection)
            return;

        var slot = source.PartySlot >= 0 ? source.PartySlot : 0;
        if ((uint)slot >= 8u)
            return;

        _playerBySlot[slot] = source.EntityId;
        _cloneBySlot[slot] = tether.TargetEntityId;
        Blackboard.SetEntityId(TEAModule.CloneEntitySlotKeys[slot], tether.TargetEntityId);
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId != (uint)TEAModule.Oid.FateProjection)
            return;

        var ownerSlot = FindOwnerSlot(actor.EntityId);
        var label = (uint)ownerSlot < 8u ? CloneRadarLabels[ownerSlot] : "CLONE";
        Blackboard.UpsertSpatialByEntity(
            TEAModule.FateCloneTag,
            actor.EntityId,
            actor.DataId,
            actor.PosXZ,
            actor.FacingRad,
            Module.CurrentPhaseId,
            nowSec,
            flags: ownerSlot >= 0 ? (uint)ownerSlot : 0u,
            exposeToRadar: true,
            radarLabel: label);
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = 0; i < world.Party.Length && i < 8; i++)
        {
            var slot = world.Party[i].PartySlot >= 0 ? world.Party[i].PartySlot : i;
            if ((uint)slot < 8u)
                _playerBySlot[slot] = world.Party[i].EntityId;
        }
    }
}

/// <summary>
/// P1 活水之手平衡与狩猎人偶提示组件。
/// </summary>
internal sealed class TeaP1HandBalanceComponent : EncounterComponent
{
    private bool _handOfPainActive;
    private float _handOfPainEndSec;

    /// <summary>构造 P1 手部平衡组件。</summary>
    public TeaP1HandBalanceComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _handOfPainActive = false;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TEAModule.Aid.HandOfPain)
        {
            _handOfPainActive = true;
            _handOfPainEndSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 3.0f;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TEAModule.Aid.HandOfPain)
            _handOfPainActive = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_handOfPainActive)
        {
            sink.SubmitCombatHint(new SdkCombatHintSpec
            {
                Kind = SdkCombatHintKind.Raidwide,
                ActionOrStatusId = (uint)TEAModule.Aid.HandOfPain,
                TriggerAtSec = _handOfPainEndSec,
                Severity = 4,
                HintCode = "tea_hand_balance"
            });
        }

        for (var i = 0; i < world.Actors.Length; i++)
        {
            var a = world.Actors[i];
            if (a.DataId == (uint)TEAModule.Oid.JagdDoll && !a.IsDead && a.IsTargetable)
            {
                sink.SubmitPriorityTarget(new SdkPriorityTargetSpec
                {
                    EntityId = a.EntityId,
                    DataId = a.DataId,
                    Kind = SdkPriorityTargetKind.FocusAdd,
                    Priority = 90,
                    ReasonCode = "tea_jagd_doll"
                });
            }
        }
    }
}

/// <summary>
/// P2/P3 麻将 1–8（Limit Cut）组件：
/// 追踪 1–8 号头标并写入黑板通道 0，向求解器提交 8 人 <see cref="SdkSlotAssignmentSpec"/>、当前跳斩/冲锋危险区与 <see cref="SdkTrailingWaveSpec"/>。
/// </summary>
internal sealed class TeaLimitCutComponent : EncounterComponent
{
    private static readonly string[] LimitCutSlotKeys =
    [
        "tea_lc_order_0", "tea_lc_order_1", "tea_lc_order_2", "tea_lc_order_3",
        "tea_lc_order_4", "tea_lc_order_5", "tea_lc_order_6", "tea_lc_order_7"
    ];

    private readonly int[] _orderBySlot = new int[8];
    private int _numCasts;
    private float _nextHitSec;
    private bool _active;

    /// <summary>构造麻将 1–8 组件。</summary>
    public TeaLimitCutComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <summary>获取指定小队槽位的麻将序号（1..8，未分配为 0）。</summary>
    public int GetOrder(int slot) => (uint)slot < 8u ? _orderBySlot[slot] : 0;

    /// <summary>已完成麻将次数（0..8）。</summary>
    public int NumCasts => _numCasts;

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_orderBySlot, 0, 8);
        _numCasts = 0;
        _nextHitSec = 0f;
        _active = false;
    }

    /// <inheritdoc />
    public override void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec)
    {
        if (iconId < (uint)TEAModule.IconId.Icon1 || iconId > (uint)TEAModule.IconId.Icon8)
            return;

        var order = (int)(iconId - (uint)TEAModule.IconId.Icon1) + 1;
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        if ((uint)slot < 8u)
        {
            _orderBySlot[slot] = order;
            _active = true;
            _nextHitSec = nowSec + 9.5f;
            Blackboard.SetInt64(LimitCutSlotKeys[slot], order);
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TEAModule.Aid.AlphaSwordP2)
        {
            _numCasts++;
            _nextHitSec = nowSec + 1.5f;
        }
        else if (cast.ActionId is (uint)TEAModule.Aid.SuperBlasstyChargeP2 or (uint)TEAModule.Aid.SuperBlasstyChargeP3)
        {
            _numCasts++;
            _nextHitSec = nowSec + 2.7f;
            if (_numCasts >= 8)
                _active = false;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active || _numCasts >= 8)
            return;

        // 按 p2.limit_cut 攻略构型构建 8 个麻将站位槽位并标注 SlotUptimeAffinity。
        var strategy = Module.ActiveStrategy;
        var isGame8 = strategy.IsOption(TEAModule.OptP2LimitCut, "Game8_ClockwiseSplit");
        var isNaPf = strategy.IsOption(TEAModule.OptP2LimitCut, "NaPf_BackWall");
        var roleOrder = strategy.RolePriorityOrder;
        var slots = default(SdkSlotBuffer8);
        for (var i = 0; i < 8; i++)
        {
            float angle;
            float radius;
            if (isGame8)
            {
                angle = (i * (MathF.PI * 0.25f)) - (MathF.PI * 0.5f);
                radius = 15.5f;
            }
            else if (isNaPf)
            {
                angle = -(i * (MathF.PI * 0.25f)) + (MathF.PI * 0.5f);
                radius = 17.5f;
            }
            else
            {
                // 1256 北半场 / 3478 南半场
                var isNorthGroup = i is 0 or 1 or 4 or 5;
                var localIdx = i is 0 or 2 ? 0 : (i is 1 or 3 ? 1 : (i is 4 or 6 ? 2 : 3));
                angle = isNorthGroup
                    ? (-MathF.PI * 0.85f) + (localIdx * (MathF.PI * 0.23f))
                    : (MathF.PI * 0.15f) + (localIdx * (MathF.PI * 0.23f));
                radius = 16.5f;
            }

            var pref = roleOrder[i];
            var affinity = pref is PartyPosition.MT or PartyPosition.ST or PartyPosition.D1 or PartyPosition.D2
                ? SlotUptimeAffinity.MeleeMaxUptime
                : (pref == PartyPosition.D3 ? SlotUptimeAffinity.OuterBait : SlotUptimeAffinity.CasterLowMove);
            var dir = SdkMath.DirectionFromFacing(angle);
            slots[i] = new SdkSlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = TEAModule.ArenaCenterXZ + (dir * radius),
                CoreRadiusYalms = 1.5f,
                PairGroupId = (byte)(i / 2),
                PreferredPosition = pref,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = affinity
            };
        }

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)TEAModule.Aid.AlphaSwordP2,
            StageIndex = (byte)Math.Min(_numCasts / 2, 3),
            Mode = SdkSlotAssignmentMode.PriorityQueue,
            SlotCount = 8,
            Slots = slots,
            ResolveAtSec = _nextHitSec > world.NowSec ? _nextHitSec : world.NowSec + 2.0f,
            AllowedPartyMask = PartyBitMask.All8
        });

        // 麻将顺次穿尾波提示（每两跳一波）
        sink.SubmitTrailingWave(new SdkTrailingWaveSpec
        {
            WaveId = 184840u,
            OriginXZ = TEAModule.ArenaCenterXZ,
            DirectionXZ = new Vector2(1f, 0f),
            RadiusYalms = 5.0f,
            StepDistanceYalms = 4.0f,
            IntervalSec = 2.5f,
            FirstHitAtSec = _nextHitSec > world.NowSec ? _nextHitSec : world.NowSec + 1.5f,
            RemainingSteps = Math.Max(1, 8 - _numCasts)
        });
    }
}

/// <summary>
/// P2 双体传毒（Nisi α/β/γ/δ）<see cref="SdkDebuffWaveSpec"/> 组件。
/// </summary>
internal sealed class TeaP2NisiComponent : EncounterComponent
{
    private readonly byte[] _currentNisi = new byte[8];
    private readonly byte[] _judgmentNisi = new byte[8];
    private float _earliestExpireSec;

    /// <summary>构造 P2 传毒组件。</summary>
    public TeaP2NisiComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        Array.Clear(_currentNisi, 0, 8);
        Array.Clear(_judgmentNisi, 0, 8);
        _earliestExpireSec = 0f;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        if ((uint)slot >= 8u)
            return;

        var decree = status.StatusId switch
        {
            (uint)TEAModule.Sid.FinalDecreeNisiAlpha => (byte)1,
            (uint)TEAModule.Sid.FinalDecreeNisiBeta => (byte)2,
            (uint)TEAModule.Sid.FinalDecreeNisiGamma => (byte)3,
            (uint)TEAModule.Sid.FinalDecreeNisiDelta => (byte)4,
            _ => (byte)0
        };
        if (decree != 0)
        {
            _currentNisi[slot] = decree;
            var exp = nowSec + MathF.Max(10f, status.RemainingSec);
            if (_earliestExpireSec <= nowSec || exp < _earliestExpireSec)
                _earliestExpireSec = exp;
            return;
        }

        var judge = status.StatusId switch
        {
            (uint)TEAModule.Sid.FinalJudgmentNisiAlpha => (byte)1,
            (uint)TEAModule.Sid.FinalJudgmentNisiBeta => (byte)2,
            (uint)TEAModule.Sid.FinalJudgmentNisiGamma => (byte)3,
            (uint)TEAModule.Sid.FinalJudgmentNisiDelta => (byte)4,
            _ => (byte)0
        };
        if (judge != 0)
            _judgmentNisi[slot] = judge;
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        var slot = actor.PartySlot >= 0 ? actor.PartySlot : 0;
        if ((uint)slot < 8u && status.StatusId is (uint)TEAModule.Sid.FinalDecreeNisiAlpha
            or (uint)TEAModule.Sid.FinalDecreeNisiBeta
            or (uint)TEAModule.Sid.FinalDecreeNisiGamma
            or (uint)TEAModule.Sid.FinalDecreeNisiDelta)
        {
            _currentNisi[slot] = 0;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var mask = PartyBitMask.Empty;
        for (var i = 0; i < 8; i++)
        {
            if (_currentNisi[i] != 0)
                mask = mask.With(i);
        }

        if (mask.IsEmpty)
            return;

        var selfSlot = world.PlayerSlot >= 0 ? world.PlayerSlot : 0;
        var myNisi = (uint)selfSlot < 8u ? _currentNisi[selfSlot] : (byte)0;

        sink.SubmitDebuffWave(new SdkDebuffWaveSpec
        {
            WaveId = 184940u,
            StatusId = (uint)TEAModule.Sid.FinalDecreeNisiAlpha,
            AffectedPartyMask = mask,
            RadiusYalms = 2.5f,
            ResolveAtSec = _earliestExpireSec > world.NowSec ? _earliestExpireSec : world.NowSec + 15f,
            RequiresSpread = myNisi != 0
        });

        // 防止异色毒误碰
        if (myNisi != 0)
        {
            for (var i = 0; i < world.Party.Length; i++)
            {
                var ally = world.Party[i];
                var s = ally.PartySlot >= 0 ? ally.PartySlot : i;
                if (ally.EntityId == world.Player.EntityId || (uint)s >= 8u || _currentNisi[s] == 0 || _currentNisi[s] == myNisi)
                    continue;

                sink.SubmitHazard(SdkHazardSpec.Circle(ally.PosXZ, 2.5f, world.NowSec, world.NowSec + 3.0f, SdkHazardCertainty.AllyOwnedDynamic, ally.EntityId, 184950u + (uint)i));
            }
        }
    }
}

/// <summary>
/// P2 双体水雷压缩、冰火导弹与超级跳跃组件。
/// </summary>
internal sealed class TeaP2ElementsComponent : EncounterComponent
{
    private ulong _waterTargetId;
    private float _waterEndSec;
    private ulong _lightningTargetId;
    private float _lightningEndSec;

    /// <summary>构造 P2 水雷冰火组件。</summary>
    public TeaP2ElementsComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _waterTargetId = 0UL;
        _lightningTargetId = 0UL;
    }

    /// <inheritdoc />
    public override void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)TEAModule.Sid.CompressedWater)
        {
            _waterTargetId = actor.EntityId;
            _waterEndSec = nowSec + MathF.Max(4f, status.RemainingSec);
        }
        else if (status.StatusId == (uint)TEAModule.Sid.CompressedLightning)
        {
            _lightningTargetId = actor.EntityId;
            _lightningEndSec = nowSec + MathF.Max(4f, status.RemainingSec);
        }
    }

    /// <inheritdoc />
    public override void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec)
    {
        if (status.StatusId == (uint)TEAModule.Sid.CompressedWater && actor.EntityId == _waterTargetId)
            _waterTargetId = 0UL;
        else if (status.StatusId == (uint)TEAModule.Sid.CompressedLightning && actor.EntityId == _lightningTargetId)
            _lightningTargetId = 0UL;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (_waterTargetId != 0UL && world.NowSec <= _waterEndSec && world.TryFindActor(_waterTargetId, out var water))
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = 184960u,
                StatusId = (uint)TEAModule.Sid.CompressedWater,
                AffectedPartyMask = PartyBitMask.All8,
                TargetXZ = water.PosXZ,
                RadiusYalms = 8.0f,
                ResolveAtSec = _waterEndSec,
                RequiresStack = true
            });
        }

        if (_lightningTargetId != 0UL && world.NowSec <= _lightningEndSec && world.TryFindActor(_lightningTargetId, out var light))
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = 184970u,
                StatusId = (uint)TEAModule.Sid.CompressedLightning,
                AffectedPartyMask = PartyBitMask.All8,
                TargetXZ = light.PosXZ,
                RadiusYalms = 8.0f,
                ResolveAtSec = _lightningEndSec,
                RequiresStack = true
            });
        }
    }
}

/// <summary>
/// P3 次元断绝（Wormhole Formation）组件：
/// 结合麻将 1–8 槽位、三波虫洞踩圈（5/6 → 7/8 → 1/2）与 <see cref="SdkSprintPriority.MandatoryHard"/> 疾跑窗。
/// </summary>
internal sealed class TeaP3WormholeComponent : EncounterComponent
{
    private readonly Vector2[] _wormholes = new Vector2[4];
    private int _wormholeCount;
    private int _soakWave;
    private float _wormholeStartSec;
    private bool _active;

    /// <summary>构造 P3 次元断绝虫洞组件。</summary>
    public TeaP3WormholeComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _wormholeCount = 0;
        _soakWave = 0;
        _wormholeStartSec = 0f;
        _active = false;
    }

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TEAModule.Aid.WormholeFormation)
        {
            _active = true;
            _wormholeStartSec = nowSec;
            _soakWave = 0;
        }
    }

    /// <inheritdoc />
    public override void OnActorCreated(in EncounterActor actor, float nowSec)
    {
        if (actor.DataId == (uint)TEAModule.Oid.Wormhole1 && _wormholeCount < _wormholes.Length)
        {
            _wormholes[_wormholeCount++] = actor.PosXZ;
            _active = true;
            if (_wormholeStartSec <= 0f)
                _wormholeStartSec = nowSec;
        }
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        switch (cast.ActionId)
        {
            case (uint)TEAModule.Aid.Repentance1: _soakWave = 1; break;
            case (uint)TEAModule.Aid.Repentance2: _soakWave = 2; break;
            case (uint)TEAModule.Aid.Repentance3: _soakWave = 3; _active = false; break;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active || _soakWave >= 3)
            return;

        if (world.NowSec <= _wormholeStartSec + 15.0f)
        {
            sink.SubmitSprintWindow(new SdkSprintWindowSpec
            {
                WindowId = 185420u,
                Priority = SdkSprintPriority.MandatoryHard,
                StartSec = _wormholeStartSec,
                EndSec = _wormholeStartSec + 12.0f,
                MinDistanceYalms = 18.0f,
                ReasonCode = "tea_wormhole"
            });
        }

        if (_wormholeCount == 0)
            return;

        var selfSlot = world.PlayerSlot >= 0 ? world.PlayerSlot : 0;
        var lc = Module.FindComponent<TeaLimitCutComponent>();
        var myOrder = lc?.GetOrder(selfSlot) ?? 0;
        var shouldSoak = myOrder switch
        {
            5 or 6 => _soakWave == 0,
            7 or 8 => _soakWave == 1,
            1 or 2 => _soakWave == 2,
            _ => false
        };

        var radius = _soakWave switch { 0 => 8f, 1 => 6f, _ => 3f };
        var strategy = Module.ActiveStrategy;
        var isWestOddEastEven = strategy.IsOption(TEAModule.OptP3WormholePriority, "Game8_WestOddEastEven");
        var isNaPfReverse = strategy.IsOption(TEAModule.OptP3WormholePriority, "NaPf_OddLeftEvenRight");
        var roleOrder = strategy.RolePriorityOrder;

        var firstHole = _wormholes[0];
        var secondHole = _wormholeCount > 1 ? _wormholes[1] : firstHole;
        if (_wormholeCount > 1)
        {
            if ((isWestOddEastEven && firstHole.X > secondHole.X)
                || (isNaPfReverse && firstHole.X < secondHole.X))
            {
                (firstHole, secondHole) = (secondHole, firstHole);
            }
        }

        var slots = default(SdkSlotBuffer8);
        var slotCount = Math.Min(_wormholeCount, 2);
        for (var i = 0; i < slotCount; i++)
        {
            var pos = i == 0 ? firstHole : secondHole;
            var pref = roleOrder[i % roleOrder.Length];
            slots[i] = new SdkSlotCandidate
            {
                SlotIndex = (byte)i,
                AnchorXZ = pos,
                CoreRadiusYalms = radius,
                PreferredPosition = pref,
                AllowedPositions = PartyPositionMask.All,
                IsVitalSlot = true,
                UptimeAffinity = i == 0 ? SlotUptimeAffinity.MeleeMaxUptime : SlotUptimeAffinity.RangedFlex
            };
        }

        sink.SubmitSlotAssignment(new SdkSlotAssignmentSpec
        {
            RuleId = (uint)TEAModule.Aid.WormholeFormation,
            StageIndex = (byte)_soakWave,
            Mode = SdkSlotAssignmentMode.PriorityQueue,
            SlotCount = (byte)slotCount,
            Slots = slots,
            ResolveAtSec = world.NowSec + 4.0f,
            AllowedPartyMask = PartyBitMask.All8
        });

        if (shouldSoak)
        {
            var chosen = (myOrder & 1) != 0 ? firstHole : secondHole;
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = chosen,
                RadiusYalms = radius * 0.8f,
                Weight = 14.0f,
                StartSec = world.NowSec,
                EndSec = world.NowSec + 4.0f,
                IsMandatory = true
            });
        }
    }
}

/// <summary>
/// P4 完美亚历山大行动/静止命令（Ordained Motion / Stillness）<see cref="SdkKinematicsSpec"/> 组件。
/// </summary>
internal sealed class TeaP4StillnessMotionComponent : EncounterComponent
{
    private bool _active;
    private bool _mustMove;
    private float _startSec;
    private float _endSec;

    /// <summary>构造 P4 动/静命令组件。</summary>
    public TeaP4StillnessMotionComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _active = false;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId == (uint)TEAModule.Aid.OrdainedMotion)
        {
            _active = true;
            _mustMove = true;
            _startSec = nowSec;
            _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4.0f;
        }
        else if (cast.ActionId == (uint)TEAModule.Aid.OrdainedStillness)
        {
            _active = true;
            _mustMove = false;
            _startSec = nowSec;
            _endSec = cast.EndSec > nowSec ? cast.EndSec : nowSec + 4.0f;
        }
    }

    /// <inheritdoc />
    public override void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId is (uint)TEAModule.Aid.OrdainedMotion or (uint)TEAModule.Aid.OrdainedStillness)
            _active = false;
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        if (!_active)
            return;

        sink.SubmitKinematicsOverride(new SdkKinematicsSpec
        {
            Kind = _mustMove ? SdkKinematicsKind.Freezing : SdkKinematicsKind.Pyretic,
            OriginXZ = world.Player.PosXZ,
            StartSec = _startSec,
            EndSec = _endSec,
            TargetPartyMask = PartyBitMask.All8
        });
    }
}

/// <summary>
/// P4 未来观测 α / β（Fate Calibration Alpha / Beta）核心分身投影组件：
/// 结合 <see cref="TeaFateProjectionTracker"/> 跨帧 <c>Player ↔ Clone</c> 映射，
/// 发射 <see cref="SdkCloneProjectionSpec"/>（3 分身十字圣礼 / β 月环与跳）、<see cref="SdkKinematicsSpec"/>（α 二段动静）与安全区目标。
/// </summary>
internal sealed class TeaP4FateCalibrationComponent : EncounterComponent
{
    private readonly ulong[] _sacramentCloneIds = new ulong[4];
    private readonly Vector2[] _sacramentOrigins = new Vector2[4];
    private readonly float[] _sacramentFacings = new float[4];
    private readonly float[] _sacramentResolveSec = new float[4];
    private int _sacramentCount;

    private ulong _betaDonutCloneId;
    private Vector2 _betaDonutOrigin;
    private float _betaDonutResolveSec;

    private int _defamationSlot = -1;
    private int _sharedSentenceSlot = -1;
    private PartyBitMask _aggravatedMask;
    private float _alphaResolveSec;

    private bool _betaSpread;
    private bool _betaStack;
    private float _betaOpticalResolveSec;

    /// <summary>构造未来观测 α/β 组件。</summary>
    public TeaP4FateCalibrationComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset()
    {
        _sacramentCount = 0;
        _betaDonutCloneId = 0UL;
        _defamationSlot = -1;
        _sharedSentenceSlot = -1;
        _aggravatedMask = PartyBitMask.Empty;
        _alphaResolveSec = 0f;
        _betaSpread = false;
        _betaStack = false;
        _betaOpticalResolveSec = 0f;
    }

    /// <inheritdoc />
    public override void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        var proj = Module.FindComponent<TeaFateProjectionTracker>();

        switch (cast.ActionId)
        {
            case (uint)TEAModule.Aid.FateCalibrationAlphaOrdainedMotion1:
                Blackboard.ClearSequence(TEAModule.AlphaStillnessLane);
                Blackboard.PushSequenceByte(TEAModule.AlphaStillnessLane, 1);
                break;

            case (uint)TEAModule.Aid.FateCalibrationAlphaOrdainedStillness1:
                Blackboard.ClearSequence(TEAModule.AlphaStillnessLane);
                Blackboard.PushSequenceByte(TEAModule.AlphaStillnessLane, 2);
                break;

            case (uint)TEAModule.Aid.FateCalibrationAlphaOrdainedMotion2:
                Blackboard.PushSequenceByte(TEAModule.AlphaStillnessLane, 1);
                break;

            case (uint)TEAModule.Aid.FateCalibrationAlphaOrdainedStillness2:
                Blackboard.PushSequenceByte(TEAModule.AlphaStillnessLane, 2);
                break;

            case (uint)TEAModule.Aid.FateCalibrationAlphaDefamation:
            {
                var slot = proj?.FindOwnerSlot(cast.TargetEntityId) ?? -1;
                if (slot >= 0)
                {
                    _defamationSlot = slot;
                    _alphaResolveSec = nowSec + 18.0f;
                    Blackboard.SetInt64("tea_alpha_defamation_slot", slot);
                }
                break;
            }

            case (uint)TEAModule.Aid.FateCalibrationAlphaSharedSentence:
            {
                var slot = proj?.FindOwnerSlot(cast.TargetEntityId) ?? -1;
                if (slot >= 0)
                {
                    _sharedSentenceSlot = slot;
                    _alphaResolveSec = nowSec + 18.0f;
                    Blackboard.SetInt64("tea_alpha_shared_slot", slot);
                }
                break;
            }

            case (uint)TEAModule.Aid.FateCalibrationAlphaAggravatedAssault:
            {
                var slot = proj?.FindOwnerSlot(cast.TargetEntityId) ?? -1;
                if (slot >= 0)
                {
                    _aggravatedMask = _aggravatedMask.With(slot);
                    Blackboard.SetBitMask("tea_alpha_aggravated_mask", _aggravatedMask);
                }
                break;
            }

            case (uint)TEAModule.Aid.FateCalibrationAlphaSacrament:
                if (_sacramentCount < _sacramentCloneIds.Length)
                {
                    _sacramentCloneIds[_sacramentCount] = caster.EntityId;
                    _sacramentOrigins[_sacramentCount] = caster.PosXZ;
                    _sacramentFacings[_sacramentCount] = caster.FacingRad;
                    _sacramentResolveSec[_sacramentCount] = nowSec + 16.0f;
                    _sacramentCount++;
                }
                break;

            case (uint)TEAModule.Aid.FateCalibrationAlphaResolveSacrament:
                _sacramentCount = 0;
                break;

            case (uint)TEAModule.Aid.FateCalibrationAlphaResolveOrdainedMotion:
            case (uint)TEAModule.Aid.FateCalibrationAlphaResolveOrdainedStillness:
                Blackboard.TryPopSequenceByte(TEAModule.AlphaStillnessLane, out _);
                break;

            case (uint)TEAModule.Aid.FateCalibrationBetaDonut:
                _betaDonutCloneId = caster.EntityId;
                _betaDonutOrigin = caster.PosXZ;
                _betaDonutResolveSec = nowSec + 14.0f;
                break;

            case (uint)TEAModule.Aid.FateCalibrationBetaRadiantSacrament:
                _betaDonutCloneId = 0UL;
                break;

            case (uint)TEAModule.Aid.FateCalibrationBetaKillBeaconSpread:
                _betaSpread = true;
                _betaStack = false;
                _betaOpticalResolveSec = nowSec + 12.0f;
                break;

            case (uint)TEAModule.Aid.FateCalibrationBetaKillBeaconStack:
                _betaStack = true;
                _betaSpread = false;
                _betaOpticalResolveSec = nowSec + 12.0f;
                break;

            case (uint)TEAModule.Aid.IndividualReprobation:
            case (uint)TEAModule.Aid.CollectiveReprobation:
                _betaSpread = false;
                _betaStack = false;
                break;
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        var proj = Module.FindComponent<TeaFateProjectionTracker>();
        var selfSlot = world.PlayerSlot >= 0 ? world.PlayerSlot : 0;

        // 1. 未来观测 α 3 个分身的十字圣礼投影（CloneProjectionRule）
        for (var i = 0; i < _sacramentCount; i++)
        {
            if (world.NowSec > _sacramentResolveSec[i] + 0.5f)
                continue;

            sink.SubmitCloneProjection(new SdkCloneProjectionSpec
            {
                CloneEntityId = _sacramentCloneIds[i],
                SourceEntityId = world.HasPrimaryBoss ? world.PrimaryBoss.EntityId : 0UL,
                OriginXZ = _sacramentOrigins[i],
                FacingRad = _sacramentFacings[i],
                Shape = SdkHazardShape.Cross,
                Param1 = 100f,
                Param2 = 8f,
                ResolveAtSec = _sacramentResolveSec[i]
            });

            sink.SubmitHazard(SdkHazardSpec.Cross(
                _sacramentOrigins[i],
                _sacramentFacings[i],
                100f,
                8f,
                MathF.Max(world.NowSec, _sacramentResolveSec[i] - 3.0f),
                _sacramentResolveSec[i],
                ownerEntityId: _sacramentCloneIds[i],
                id: 185690u + (uint)i,
                dangerWeight: 4.5f));
        }

        // 2. 未来观测 α 动/静队列首项下发运动学覆写
        if (Blackboard.TryPeekSequenceByte(TEAModule.AlphaStillnessLane, out var nextCmd))
        {
            sink.SubmitKinematicsOverride(new SdkKinematicsSpec
            {
                Kind = nextCmd == 1 ? SdkKinematicsKind.Freezing : SdkKinematicsKind.Pyretic,
                OriginXZ = world.Player.PosXZ,
                StartSec = world.NowSec,
                EndSec = world.NowSec + 4.0f,
                TargetPartyMask = PartyBitMask.All8
            });
        }

        // 3. 未来观测 α 映射回本体的大圈（Defamation 30y）与分摊（SharedSentence 4y）
        if (_defamationSlot >= 0 && world.NowSec <= _alphaResolveSec)
        {
            var defPlayerId = proj?.GetOwnerPlayerId(_defamationSlot) ?? 0UL;
            if (defPlayerId != 0UL && defPlayerId != world.Player.EntityId && world.TryFindActor(defPlayerId, out var defActor))
            {
                sink.SubmitHazard(SdkHazardSpec.Circle(defActor.PosXZ, 28.0f, world.NowSec, _alphaResolveSec, SdkHazardCertainty.AllyOwnedDynamic, defPlayerId, 185960u, dangerWeight: 5.0f));
            }
            else if (_defamationSlot == selfSlot)
            {
                var safeDir = FindSafeQuadrantDirection(in world);
                sink.SubmitGoal(new SdkGoalSpec
                {
                    Kind = SdkGoalKind.PointAnchor,
                    TargetXZ = TEAModule.ArenaCenterXZ + (safeDir * 18.0f),
                    RadiusYalms = 1.5f,
                    Weight = 14.0f,
                    StartSec = world.NowSec,
                    EndSec = _alphaResolveSec,
                    IsMandatory = true
                });
            }
        }

        if (_sharedSentenceSlot >= 0 && world.NowSec <= _alphaResolveSec && _defamationSlot != selfSlot)
        {
            var safeDir = FindSafeQuadrantDirection(in world);
            var sideOffset = _aggravatedMask.Has(selfSlot)
                ? new Vector2(-safeDir.Y, safeDir.X) * 4.5f
                : new Vector2(safeDir.Y, -safeDir.X) * 4.5f;
            sink.SubmitGoal(new SdkGoalSpec
            {
                Kind = SdkGoalKind.SoakDisk,
                TargetXZ = TEAModule.ArenaCenterXZ - (safeDir * 16.0f) + sideOffset,
                RadiusYalms = 2.0f,
                Weight = 11.0f,
                StartSec = world.NowSec,
                EndSec = _alphaResolveSec,
                IsMandatory = true
            });
        }

        // 4. 未来观测 β 月环分身投影（CloneProjectionRule）与照准分摊/分散
        if (_betaDonutCloneId != 0UL && world.NowSec <= _betaDonutResolveSec)
        {
            sink.SubmitCloneProjection(new SdkCloneProjectionSpec
            {
                CloneEntityId = _betaDonutCloneId,
                SourceEntityId = world.HasPrimaryBoss ? world.PrimaryBoss.EntityId : 0UL,
                OriginXZ = _betaDonutOrigin,
                Shape = SdkHazardShape.Donut,
                Param1 = 60f,
                Param2 = 8f,
                ResolveAtSec = _betaDonutResolveSec
            });

            sink.SubmitHazard(SdkHazardSpec.Donut(
                _betaDonutOrigin,
                8f,
                60f,
                MathF.Max(world.NowSec, _betaDonutResolveSec - 3.0f),
                _betaDonutResolveSec,
                ownerEntityId: _betaDonutCloneId,
                id: 185660u,
                dangerWeight: 4.5f));
        }

        if ((_betaSpread || _betaStack) && world.NowSec <= _betaOpticalResolveSec)
        {
            sink.SubmitDebuffWave(new SdkDebuffWaveSpec
            {
                WaveId = 185940u,
                AffectedPartyMask = PartyBitMask.All8,
                RadiusYalms = 6.0f,
                ResolveAtSec = _betaOpticalResolveSec,
                RequiresSpread = _betaSpread,
                RequiresStack = _betaStack
            });
        }
    }

    private Vector2 FindSafeQuadrantDirection(in EncounterWorldView world)
    {
        for (var i = 0; i < world.Actors.Length; i++)
        {
            var a = world.Actors[i];
            if (a.DataId != (uint)TEAModule.Oid.PerfectAlexander)
                continue;
            if (world.HasPrimaryBoss && a.EntityId == world.PrimaryBoss.EntityId)
                continue;

            var isCastingCross = false;
            for (var k = 0; k < _sacramentCount; k++)
            {
                if (_sacramentCloneIds[k] == a.EntityId)
                {
                    isCastingCross = true;
                    break;
                }
            }

            if (!isCastingCross && Vector2.DistanceSquared(a.PosXZ, TEAModule.ArenaCenterXZ) > 4f)
                return Vector2.Normalize(a.PosXZ - TEAModule.ArenaCenterXZ);
        }

        return new Vector2(0f, -1f);
    }
}

/// <summary>
/// P4 圣裁（Almighty Judgment）三波 6y 连续炸裂穿尾组件。
/// </summary>
internal sealed class TeaP4AlmightyJudgmentComponent : EncounterComponent
{
    private readonly Vector2[] _origins = new Vector2[24];
    private readonly float[] _hitSec = new float[24];
    private int _count;

    /// <summary>构造 P4 圣裁组件。</summary>
    public TeaP4AlmightyJudgmentComponent(EncounterModule module)
        : base(module)
    {
    }

    /// <inheritdoc />
    public override void Reset() => _count = 0;

    /// <inheritdoc />
    public override void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec)
    {
        if (cast.ActionId != (uint)TEAModule.Aid.AlmightyJudgmentVisual || _count >= _origins.Length)
            return;

        _origins[_count] = caster.PosXZ;
        _hitSec[_count] = nowSec + 8.0f;
        _count++;
    }

    /// <inheritdoc />
    public override void Update(in EncounterWorldView world)
    {
        for (var i = _count - 1; i >= 0; i--)
        {
            if (world.NowSec > _hitSec[i] + 0.2f)
            {
                var rem = _count - i - 1;
                if (rem > 0)
                {
                    Array.Copy(_origins, i + 1, _origins, i, rem);
                    Array.Copy(_hitSec, i + 1, _hitSec, i, rem);
                }
                _count--;
            }
        }
    }

    /// <inheritdoc />
    public override void Emit(in EncounterWorldView world, ITrustMechanicSink sink)
    {
        for (var i = 0; i < _count; i++)
        {
            sink.SubmitHazard(SdkHazardSpec.Circle(
                _origins[i],
                6.0f,
                MathF.Max(world.NowSec, _hitSec[i] - 2.0f),
                _hitSec[i],
                id: 185760u + (uint)i,
                dangerWeight: 4.5f,
                isTrailingWave: true));
        }

        if (_count > 0)
        {
            sink.SubmitTrailingWave(new SdkTrailingWaveSpec
            {
                WaveId = 185769u,
                OriginXZ = _origins[0],
                DirectionXZ = new Vector2(1f, 0f),
                RadiusYalms = 6.0f,
                StepDistanceYalms = 6.0f,
                IntervalSec = 2.0f,
                FirstHitAtSec = _hitSec[0],
                RemainingSteps = 3
            });
        }
    }
}
