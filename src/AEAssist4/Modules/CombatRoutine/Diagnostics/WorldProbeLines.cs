using System.Globalization;
using System.Numerics;
using System.Text;
using AEAssist4.CombatRoutine.JobFacts;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.CombatRoutine;

// `WorldProbe` 的纯格式化层：把一帧里的事实拼成一行稳定、可被脚本解析的 `字段=值` 文本。
//
// **格式一旦发出去就是脚本的输入**，改 token 名等于改分析脚本，跟着一起改。
// 约定：
//   * 行首固定 `WORLD <kind>`，字段之间用 ` | ` 分隔，字段是 `key=value`；
//   * 一个字段内需要多个子值时用 `,` 分项、`:` 分键值（`tgt=id:9,data:100,...`）；
//   * **值里不出现空格与 `|`**，否则脚本要处理引号；路径这类可能带空格的值放行尾；
//   * 未知事实写 `-`（不是 `0`）——两者的区别是"没读到"与"真的是 0"，这正是本仓反复强调的那条口径。
public static class WorldProbeLines
{
    /// <summary>浮点一律用固定小数点、invariant 文化：日志是给脚本读的，逗号小数点会让整列错位。</summary>
    internal static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>开始一行：清空缓冲并写上 `WORLD &lt;kind&gt; | t=&lt;毫秒&gt;`。</summary>
    public static StringBuilder Begin(StringBuilder builder, string kind, long nowMs) =>
        builder.Clear().Append("WORLD ").Append(kind).Append(" | t=").Append(nowMs);

    public static void Field(StringBuilder builder, string key, long value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, long? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, int value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, int? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, uint value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, uint? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, byte value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, byte? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, float value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value.ToString("F2", Invariant));

    public static void Field(StringBuilder builder, string key, float? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value is { } actual ? Fixed(actual) : "-");

    public static void Field(StringBuilder builder, string key, ushort? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, ulong value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value);

    public static void Field(StringBuilder builder, string key, ulong? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value?.ToString(Invariant) ?? "-");

    public static void Field(StringBuilder builder, string key, bool value) =>
        builder.Append(" | ").Append(key).Append('=').Append(value ? '1' : '0');

    public static void Field(StringBuilder builder, string key, bool? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(Tri(value));

    public static void Field(StringBuilder builder, string key, string? value) =>
        builder.Append(" | ").Append(key).Append('=').Append(string.IsNullOrEmpty(value) ? "-" : value);

    /// <summary>三态布尔：`1` / `0` / `-`（未知）。**未知不能折成 0**，那会被读成"事实为假"。</summary>
    public static string Tri(bool? value) => value is null ? "-" : value.Value ? "1" : "0";

    /// <summary>帧头之外的本帧执行窗口：ACR 做决策时看到的那一份。</summary>
    public static void AppendWindow(StringBuilder builder, in ExecutionWindow window)
    {
        builder.Append(" | gcd=").Append(window.GcdRemainingMs?.ToString(Invariant) ?? "-")
            .Append('/').Append(window.GcdDurationMs?.ToString(Invariant) ?? "-")
            .Append(" | lock=").Append(window.AnimationLockRemainingMs?.ToString(Invariant) ?? "-")
            .Append(" | cycle=").Append(window.GcdCycle)
            .Append(" | weave=").Append(window.ConfirmedWeaveCount).Append('+').Append(window.SubmittedWeaveReservations)
            .Append('/').Append(window.AllowedWeaves)
            .Append(" | canGcd=").Append(window.CanSubmitGcd ? '1' : '0')
            .Append(" | canOgcd=").Append(window.CanSubmitOgcd ? '1' : '0')
            .Append(" | secondHalf=").Append(window.SecondHalfOpen ? '1' : '0')
            .Append(" | closed=").Append(window.ClosedForCycle ? '1' : '0');
    }

    /// <summary>本地玩家。`casting` 是 `是否在读条/动作 id/剩余毫秒` 三元组。</summary>
    public static void AppendPlayer(StringBuilder builder, in PlayerSnapshot player)
    {
        builder.Append(" | job=").Append(player.JobId?.ToString() ?? "-")
            .Append(" | lvl=").Append(player.Level?.ToString(Invariant) ?? "-")
            .Append(" | hp=").Append(player.CurrentHp?.ToString(Invariant) ?? "-")
            .Append('/').Append(player.MaxHp?.ToString(Invariant) ?? "-")
            .Append(" | mp=").Append(player.CurrentMp?.ToString(Invariant) ?? "-")
            .Append('/').Append(player.MaxMp?.ToString(Invariant) ?? "-")
            .Append(" | move=").Append(Tri(player.IsMoving))
            .Append(" | casting=").Append(Tri(player.IsCasting))
            .Append('/').Append(player.CastActionId?.ToString(Invariant) ?? "-")
            .Append('/').Append(player.CastRemainingMs?.ToString(Invariant) ?? "-")
            .Append(" | dead=").Append(Tri(player.IsDead))
            .Append(" | target=").Append(player.CurrentTargetObjectId?.ToString(Invariant) ?? "-");
        if (player.PositionYalms is { } position)
        {
            builder.Append(" | ppos=").Append(Fixed(position.X)).Append(',').Append(Fixed(position.Y)).Append(',').Append(Fixed(position.Z));
        }

        if (player.FacingRadians is { } facing)
            builder.Append(" | prot=").Append(Fixed(facing));
    }

    /// <summary>当前目标（对象形态从实体/队伍表查；查不到写 `none`，不猜）。</summary>
    public static void AppendTarget(StringBuilder builder, in CombatFrame frame)
    {
        var objectId = frame.CurrentTarget.ObjectId ?? frame.Player.CurrentTargetObjectId;
        if (objectId is not { } id || id == 0 || !TryFindCombatant(frame, id, out var entity))
        {
            builder.Append(" | tgt=none");
            return;
        }

        builder.Append(" | tgt=id:").Append(id)
            .Append(",data:").Append(entity.DataId)
            .Append(",cat:").Append(entity.Category)
            .Append(",targetable:").Append(Tri(entity.IsTargetable))
            .Append(",hp:").Append(entity.CurrentHp?.ToString(Invariant) ?? "-")
            .Append('/').Append(entity.MaxHp?.ToString(Invariant) ?? "-")
            .Append(",boss:").Append(Tri(entity.IsBoss))
            .Append(",dummy:").Append(Tri(entity.IsDummy))
            .Append(",casting:").Append(Tri(entity.IsCasting))
            .Append('/').Append(entity.CastActionId?.ToString(Invariant) ?? "-")
            .Append('/').Append(entity.CastRemainingMs?.ToString(Invariant) ?? "-");

        if (entity.HitboxRadiusYalms is { } hitbox)
            builder.Append(",hitbox:").Append(Fixed(hitbox));

        if (entity.PositionYalms is { } targetPosition && frame.Player.PositionYalms is { } playerPosition)
        {
            AppendGeometry(builder, playerPosition, frame.Player.FacingRadians, targetPosition, entity.FacingRadians);
        }
    }

    /// <summary>位置类目标（地面 AOE）只报坐标：它没有对象实体，编一个 hitbox/距离只会误导。</summary>
    public static void AppendLocationTarget(StringBuilder builder, in ResolvedActionTarget target)
    {
        if (target.Kind != ResolvedActionTargetKind.Location)
            return;
        builder.Append(" | tpos=").Append(Fixed(target.Location.X)).Append(',')
            .Append(Fixed(target.Location.Y)).Append(',').Append(Fixed(target.Location.Z));
    }

    /// <summary>相对几何：中心距、身位角。`rel` 是"玩家在目标朝向的哪一边"（±180 度）。</summary>
    public static void AppendGeometry(
        StringBuilder builder,
        Vector3 playerPosition,
        float? playerFacing,
        Vector3 targetPosition,
        float? targetFacing)
    {
        var dx = playerPosition.X - targetPosition.X;
        var dz = playerPosition.Z - targetPosition.Z;
        builder.Append(" | dist=").Append(Fixed(MathF.Sqrt(dx * dx + dz * dz)));
        if (targetFacing is { } facing)
            builder.Append(" | rel=").Append(Fixed(RelativeAngleDegrees(dx, dz, facing)));
        if (playerFacing is { } own)
            builder.Append(" | pface=").Append(Fixed(own));
    }

    /// <summary>遭遇/副本/门控事实。`occupied` 不在帧里（它是 condition flag），由调用方读 `IMemApiAura` 后传进来。</summary>
    public static void AppendEncounter(StringBuilder builder, in EncounterSnapshot encounter, bool occupied)
    {
        builder.Append(" | territory=").Append(encounter.TerritoryId?.ToString(Invariant) ?? "-")
            .Append(" | content=").Append(encounter.ContentId?.ToString(Invariant) ?? "-")
            .Append(" | duty=").Append(encounter.DutyState?.ToString() ?? "-")
            .Append(" | inCombat=").Append(Tri(encounter.InCombat))
            .Append(" | boss=").Append(Tri(encounter.InBossBattle))
            .Append(" | mission=").Append(Tri(encounter.InMission))
            .Append(" | deep=").Append(Tri(encounter.InDeepDungeon))
            .Append(" | pvp=").Append(Tri(encounter.IsPvp))
            .Append(" | highEnd=").Append(Tri(encounter.IsHighEndDuty))
            .Append(" | lvlSync=").Append(Tri(encounter.IsLevelSynced))
            .Append(" | syncLvl=").Append(encounter.SyncedLevel?.ToString(Invariant) ?? "-")
            .Append(" | weather=").Append(encounter.WeatherId?.ToString(Invariant) ?? "-")
            .Append(" | between=").Append(Tri(encounter.IsBetweenAreas))
            .Append(" | occupied=").Append(occupied ? '1' : '0')
            .Append(" | countdown=").Append(encounter.CountdownRemainingMs?.ToString(Invariant) ?? "-")
            .Append(" | combatElapsed=").Append(encounter.CombatElapsedMs?.ToString(Invariant) ?? "-");
    }

    /// <summary>实体/队伍/敌对计数与最近的敌人距离。</summary>
    public static void AppendFrameCounts(StringBuilder builder, in CombatFrame frame)
    {
        var entities = frame.Entities.Span;
        var hostiles = 0;
        var alive = 0;
        var nearest = float.MaxValue;
        var nearestFacing = (float?)null;
        var nearestDataId = (uint?)null;
        var nearestPosition = default(Vector3);
        var player = frame.Player.PositionYalms;
        foreach (var entity in entities)
        {
            if (entity.Category == CombatEntityCategory.Hostile)
            {
                hostiles++;
                if (entity.IsDead != true)
                    alive++;
            }

            if (entity.IsDead == true || entity.Category != CombatEntityCategory.Hostile)
                continue;
            if (player is not { } own || entity.PositionYalms is not { } position)
                continue;
            var dx = own.X - position.X;
            var dz = own.Z - position.Z;
            var distance = MathF.Sqrt(dx * dx + dz * dz);
            if (distance >= nearest)
                continue;
            nearest = distance;
            nearestFacing = entity.FacingRadians;
            nearestDataId = entity.DataId;
            nearestPosition = position;
        }

        builder.Append(" | entities=").Append(entities.Length)
            .Append(" | hostiles=").Append(hostiles)
            .Append(" | aliveHostiles=").Append(alive)
            .Append(" | party=").Append(frame.Party.Length);
        if (nearestDataId is { } id)
        {
            builder.Append(" | nearest=").Append(id).Append(':').Append(Fixed(nearest));
            if (nearestFacing is { } facing && player is { } own)
                builder.Append(':').Append(Fixed(RelativeAngleDegrees(own.X - nearestPosition.X, own.Z - nearestPosition.Z, facing)));
        }
        else
        {
            builder.Append(" | nearest=none");
        }
    }

    /// <summary>群攻复盘用同一帧的全实体表。连被过滤或判不了几何的实体也记下来，才能区分没有目标和计数漏掉。</summary>
    public static void AppendMachinistAoeFrame(StringBuilder builder, in CombatFrame frame)
    {
        Field(builder, "session", frame.Header.RuntimeSessionId);
        Field(builder, "zone", frame.Header.TerritoryId);
        Field(builder, "level", frame.Encounter.IsLevelSynced == true ? frame.Encounter.SyncedLevel : frame.Player.Level);
        Field(builder, "hardTarget", frame.CurrentTarget.ObjectId);
        AppendPosition(builder.Append(" | ppos="), frame.Player.PositionYalms);
        Field(builder, "pface", RoundTrip(frame.Player.FacingRadians));
        Field(builder, "heat", frame.JobGauge?.Machinist?.Heat);
        Field(builder, "overheat", frame.JobGauge?.Machinist?.IsOverheated);
        Field(builder, "reassembled", FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.Reassembled));
        Field(builder, "excavatorReady", FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.ExcavatorReady));
        Field(builder, "fullMetalReady", FrameQuery.OwnedStatusRemaining(frame, frame.Player.ObjectId, MachinistJobFacts.FullMetalMachinist));
        AppendWindow(builder, frame.ExecutionWindow);

        builder.Append(" | actions=");
        var first = true;
        foreach (ref readonly var action in frame.ActionStates.Span)
        {
            if (action.CanonicalId is not (MachinistJobFacts.SpreadShot or MachinistJobFacts.Scattergun
                or MachinistJobFacts.AutoCrossbow or MachinistJobFacts.Bioblaster or MachinistJobFacts.Drill
                or MachinistJobFacts.HeatBlast or MachinistJobFacts.BlazingShot
                or MachinistJobFacts.HotShot or MachinistJobFacts.AirAnchor or MachinistJobFacts.ChainSaw
                or MachinistJobFacts.Excavator or MachinistJobFacts.FullMetalField
                or MachinistJobFacts.GaussRound or MachinistJobFacts.Ricochet
                or MachinistJobFacts.DoubleCheck or MachinistJobFacts.Checkmate))
                continue;
            if (!first)
                builder.Append(';');
            first = false;
            AppendActionState(builder, action);
            builder.Append(':').Append(action.CanonicalId).Append(':').Append(action.Availability);
        }
        if (first)
            builder.Append('-');

        var entities = frame.Entities.Span;
        Field(builder, "entityCount", entities.Length);
        builder.Append(" | entities=");
        if (entities.IsEmpty)
            builder.Append('-');
        for (var i = 0; i < entities.Length; i++)
        {
            ref readonly var entity = ref entities[i];
            if (i != 0)
                builder.Append(';');
            builder.Append(entity.ObjectId).Append(':').Append(entity.DataId).Append(':').Append(entity.Category)
                .Append(':').Append(Tri(entity.IsHostile)).Append(':').Append(Tri(entity.IsTargetable)).Append(':').Append(Tri(entity.IsDead)).Append(':');
            AppendPosition(builder, entity.PositionYalms);
            builder.Append(':').Append(RoundTrip(entity.HitboxRadiusYalms))
                .Append(':').Append(FrameQuery.OwnedStatusRemaining(frame, entity.ObjectId, MachinistJobFacts.BioblasterStatus)?.ToString(Invariant) ?? "-");
        }
    }

    private static void AppendPosition(StringBuilder builder, Vector3? position)
    {
        if (position is { } point)
            builder.Append(RoundTrip(point.X)).Append(',').Append(RoundTrip(point.Y)).Append(',').Append(RoundTrip(point.Z));
        else
            builder.Append('-');
    }

    private static string RoundTrip(float? value) => value?.ToString("R", Invariant) ?? "-";

    /// <summary>量谱：目前只有诗人那一份有内容，其余职业只报种类（`JobGaugePayload` 一帧至多一个槽位）。</summary>
    public static void AppendGauge(StringBuilder builder, in JobGaugePayload? payload)
    {
        if (payload is not { } gauge)
        {
            builder.Append(" | gauge=none");
            return;
        }

        builder.Append(" | gauge=").Append(gauge.Kind);
        if (gauge.Bard is { } bard)
        {
            builder.Append(":song=").Append(bard.ActiveSong)
                .Append(",last=").Append(bard.LastSong)
                .Append(",remain=").Append(bard.SongRemainingMs)
                .Append(",soul=").Append(bard.SoulVoice)
                .Append(",rep=").Append(bard.Repertoire)
                .Append(",codas=").Append(bard.Coda1).Append('/').Append(bard.Coda2).Append('/').Append(bard.Coda3);
        }
    }

    /// <summary>
    /// `songProc.source` 的**相关性标签**：自上帧以来用了九天连箭 = `ea`；用了别的**非 GCD** 动作 = `trait`；
    /// 其余 = `natural`。GCD 本身不产生诗心（它只加灵魂之声），所以 GCD 不让这个标签变成 `trait`。
    /// 探针看不到游戏内部"为什么加了一层诗心"，这里只写同帧发生了什么。
    /// </summary>
    public static string SongProcSource(bool empyrealArrowSinceLastFrame, bool nonGcdUseSinceLastFrame) =>
        empyrealArrowSinceLastFrame ? "ea" : nonGcdUseSinceLastFrame ? "trait" : "natural";

    /// <summary>
    /// `link.soulSource`：同帧诗心 +1 = `proc`；同帧有 GCD = `gcd`；其余 = `trait`。
    /// 真机上"灵魂之声 +5 到底跟判定还是跟 GCD"就靠这一列分辨。
    /// </summary>
    public static string SoulSource(bool repertoireChanged, bool gcdUseSinceLastFrame) =>
        repertoireChanged ? "proc" : gcdUseSinceLastFrame ? "gcd" : "trait";

    /// <summary>
    /// 一次诗心判定的前后读数。`checkIndex` 从**这首歌唱起**算 1，切歌归零；`songElapsed` 是探针第一次
    /// 看到这首歌到现在的毫秒数（不是游戏给的剩余，探针算不了真机上的绝对起点）。
    /// </summary>
    public static void AppendSongProc(
        StringBuilder builder,
        long songElapsedMs,
        int checkIndex,
        byte repBefore,
        byte repAfter,
        byte soulBefore,
        byte soulAfter,
        string source)
    {
        Field(builder, "songElapsed", songElapsedMs);
        Field(builder, "checkIndex", checkIndex);
        Field(builder, "repBefore", repBefore);
        Field(builder, "repAfter", repAfter);
        Field(builder, "soulBefore", soulBefore);
        Field(builder, "soulAfter", soulAfter);
        Field(builder, "source", source);
    }

    /// <summary>
    /// 军神加护（Army's Muse）的读数。**`museStacks`/`remainMs` 今天帧上没有**：模拟器把 Muse 层数
    /// 存在 `BardGaugeModel` 内部，切歌那一刻诗心会归零，所以窗口里的 `rep` 不是 Muse 层数。
    /// 两个未知字段写 `-`；`gcdDurationMs` 才是反推加速曲线的那一列，`rep` 是当前歌的诗心。
    /// </summary>
    public static void AppendMuse(
        StringBuilder builder,
        byte repertoire,
        long? museStacks,
        long? remainMs,
        long? gcdDurationMs,
        string sourceSong,
        long songRemainMs)
    {
        Field(builder, "rep", repertoire);
        Field(builder, "museStacks", museStacks);
        Field(builder, "remainMs", remainMs);
        Field(builder, "gcdDurationMs", gcdDurationMs);
        Field(builder, "sourceSong", sourceSong);
        Field(builder, "songRemain", songRemainMs);
    }

    /// <summary>`link` 的灵魂之声增量与来源（见 <see cref="SoulSource"/>）。</summary>
    public static void AppendLinkSoul(StringBuilder builder, int soulDelta, string soulSource)
    {
        Field(builder, "soulDelta", soulDelta);
        Field(builder, "soulSource", soulSource);
    }

    /// <summary>
    /// 一个拥有者的状态列表：`id:剩余毫秒:层数:来源`，来源 `s` = 自己施加、`o` = 他人、`-` = 未知。
    /// 能不能驱散不在这里——它随状态 id 固定，帧里已有，重复一遍只会让行更长。
    /// </summary>
    public static void AppendStatuses(
        StringBuilder builder,
        string key,
        ReadOnlySpan<StatusSnapshot> statuses,
        ulong ownerId,
        ulong selfId,
        int capacity)
    {
        builder.Append(" | ").Append(key).Append('=');
        var written = 0;
        foreach (var status in statuses)
        {
            if (status.TargetObjectId != ownerId)
                continue;
            if (written >= capacity)
            {
                builder.Append(",...");
                break;
            }

            if (written > 0)
                builder.Append(',');
            written++;
            builder.Append(status.StatusId).Append(':')
                .Append(status.RemainingMs?.ToString(Invariant) ?? "-").Append(':')
                .Append(status.Stacks?.ToString(Invariant) ?? "-").Append(':')
                .Append(status.SourceObjectId is { } source ? (source == selfId ? "s" : "o") : "-");
        }

        if (written == 0)
            builder.Append("none");
    }

    /// <summary>
    /// 状态集合的成员指纹：看"有谁、几层、还剩大约几秒"，不看逐帧的剩余时间。
    /// 秒级粒度是刻意的——同一个 DoT 被刷新时剩余会跳一大截，必须能看见；而逐帧比较会每帧一条。
    /// </summary>
    public static int StatusFingerprint(ReadOnlySpan<StatusSnapshot> statuses, ulong ownerId, int seed)
    {
        var hash = seed;
        foreach (var status in statuses)
        {
            if (status.TargetObjectId != ownerId)
                continue;
            hash = (hash * 397) ^ (int)status.StatusId;
            hash = (hash * 397) ^ (status.Stacks ?? 0);
            hash = (hash * 397) ^ (int)((status.RemainingMs ?? 0) / 1000);
        }

        return hash;
    }

    /// <summary>一条动作状态：`键:实际id:总时长:剩余:充能/上限:下一层:组:射程:可用:解锁:转好:资源:读条`。</summary>
    public static void AppendActionState(StringBuilder builder, in ActionStateSnapshot state)
    {
        builder.Append(state.ActionKey.Value).Append(':')
            .Append(state.ResolvedId?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.CooldownDurationMs?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.CooldownRemainingMs?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.CurrentCharges?.ToString(Invariant) ?? "-").Append('/')
            .Append(state.MaximumCharges?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.NextChargeRemainingMs?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.RecastGroup?.ToString(Invariant) ?? "-").Append(':')
            .Append(state.RangeYalms is { } range ? Fixed(range) : "-").Append(':')
            .Append(Tri(state.IsUsable)).Append(':')
            .Append(Tri(state.IsUnlocked)).Append(':')
            .Append(Tri(state.IsOffCooldown)).Append(':')
            .Append(Tri(state.IsResourceSufficient)).Append(':')
            .Append(state.CastTimeMs?.ToString(Invariant) ?? "-");
    }

    /// <summary>多充能动作的当前读数：`键:充能/上限:剩余/总时长`。供联动行把"诗心那一下"与充能跳变对齐。</summary>
    public static void AppendCharges(StringBuilder builder, ReadOnlySpan<ActionStateSnapshot> states, int capacity)
    {
        builder.Append(" | charges=");
        var written = 0;
        foreach (var state in states)
        {
            if (state.MaximumCharges is not { } maximum || maximum <= 1)
                continue;
            if (written >= capacity)
            {
                builder.Append(",...");
                break;
            }

            if (written++ > 0)
                builder.Append(';');
            builder.Append(state.ActionKey.Value).Append(':')
                .Append(state.CurrentCharges?.ToString(Invariant) ?? "-").Append('/')
                .Append(maximum.ToString(Invariant)).Append(':')
                .Append(state.CooldownRemainingMs?.ToString(Invariant) ?? "-").Append('/')
                .Append(state.CooldownDurationMs?.ToString(Invariant) ?? "-");
        }

        if (written == 0)
            builder.Append("none");
    }

    /// <summary>动作目标的可读表示（供 `use` 行的 `target=`）。</summary>
    public static string DescribeTarget(in ResolvedActionTarget target) => target.Kind == ResolvedActionTargetKind.ObjectId
        ? $"object:{target.ObjectId}"
        : $"location:{Fixed(target.Location.X)},{Fixed(target.Location.Y)},{Fixed(target.Location.Z)}";

    /// <summary>当前目标若在队伍表里（队友/自己），实体表可能查不到。</summary>
    public static bool TryFindCombatant(in CombatFrame frame, ulong objectId, out EntitySnapshot entity)
    {
        if (TryFindEntity(frame, objectId, out entity))
            return true;
        foreach (var member in frame.Party.Span)
        {
            if (member.ObjectId != objectId)
                continue;
            entity = new EntitySnapshot(member.ObjectId, member.JobId is { } job ? (uint)job : 0, CombatEntityCategory.PartyMember,
                member.PositionYalms, member.HitboxRadiusYalms, member.FacingRadians, null, member.IsCasting,
                member.CastActionId, member.CastRemainingMs, member.IsTargetable, false, member.IsDead, null,
                member.CurrentHp, member.MaxHp, member.CurrentMp, member.MaxMp, null);
            return true;
        }

        return false;
    }

    public static bool TryFindEntity(in CombatFrame frame, ulong objectId, out EntitySnapshot entity)
    {
        foreach (var candidate in frame.Entities.Span)
        {
            if (candidate.ObjectId != objectId)
                continue;
            entity = candidate;
            return true;
        }

        entity = default;
        return false;
    }

    // 游戏约定：朝向 f 对应方向 (sin f, cos f)，所以从目标指向玩家的方位角与朝向导数差就是身位角。
    // 用 atan2(dx, dz) 而不是 atan2(dz, dx)：这是本仓几何的统一约定（见 Contracts 约定 12）。
    private static float RelativeAngleDegrees(float dx, float dz, float facing)
    {
        var bearing = MathF.Atan2(dx, dz);
        var degrees = (bearing - facing) * (180f / MathF.PI);
        while (degrees > 180f)
            degrees -= 360f;
        while (degrees < -180f)
            degrees += 360f;
        return degrees;
    }

    private static string Fixed(float value) => value.ToString("F2", Invariant);
}
