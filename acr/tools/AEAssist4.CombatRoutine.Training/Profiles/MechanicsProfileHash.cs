using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AEAssist4.JobPack;

namespace AEAssist4.CombatRoutine.Training.Profiles;

/// <summary>
/// 技能表的规范哈希：把整张 <see cref="SimulatedActionSpec"/> 表（含前提、施加状态、量谱效果、消耗）
/// 序列化成固定文本，再取 SHA-256。
/// <para>
/// 它解决的是"机制 profile 描述的还是不是这张表"：研究资料里写的复唱/等级/威力如果和代码脱节，
/// 哈希就先对不上，而不是等到训练读数异常才有人怀疑。动作按 `ActionId` 排序，同一张表换声明顺序
/// 不改变哈希；数字一律按 invariant 文化格式化、浮点写 IEEE 位模式——否则 `sv-SE` 的负号是 U+2212，
/// 同一张表会算出两个哈希。
/// </para>
/// <para>
/// 范围只有动作表：`BardGaugeRules` / `BardDamageModifiers` / `BardRateModifiers` /
/// `BardPotencyScalings` / `BardLinearPotencyScalings` / `BardHitScalings` 与世界的实现
/// （`Advance` 顺序、快照时机）不在哈希内，由测试与真机 probe 负责。profile 的
/// `unresolved` 与 `docs/contracts/mechanics.md` 写明了这条边界。
/// </para>
/// </summary>
public static class MechanicsProfileHash
{
    /// <summary>对一张技能表算规范哈希（小写十六进制，64 字符）。重复调用逐位相同。</summary>
    public static string Compute(IReadOnlyList<SimulatedActionSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(specs);

        var ordered = new SimulatedActionSpec[specs.Count];
        for (var index = 0; index < specs.Count; index++)
            ordered[index] = specs[index];
        Array.Sort(ordered, static (left, right) =>
        {
            var byAction = left.ActionId.CompareTo(right.ActionId);
            return byAction != 0 ? byAction : left.CanonicalId.CompareTo(right.CanonicalId);
        });

        var builder = new StringBuilder(ordered.Length * 384);
        builder.Append('[');
        for (var index = 0; index < ordered.Length; index++)
        {
            if (index > 0)
                builder.Append(',');
            AppendSpec(builder, in ordered[index]);
        }

        builder.Append(']');

        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexStringLower(digest);
    }

    private static void AppendSpec(StringBuilder builder, in SimulatedActionSpec spec)
    {
        builder.Append("{\"actionId\":");
        AppendNumber(builder, spec.ActionId);
        builder.Append(",\"canonicalId\":");
        AppendNumber(builder, spec.CanonicalId);
        builder.Append(",\"kind\":");
        AppendNumber(builder, (byte)spec.Kind);
        builder.Append(",\"recast\":");
        AppendFloat(builder, spec.RecastMs);
        builder.Append(",\"charges\":");
        AppendNumber(builder, spec.Charges);
        builder.Append(",\"range\":");
        AppendFloat(builder, spec.RangeYalms);
        builder.Append(",\"cost\":");
        AppendNumber(builder, spec.ResourceCost);
        builder.Append(",\"replacementInto\":");
        AppendNumber(builder, spec.ReplacementInto);
        builder.Append(",\"castMs\":");
        AppendNumber(builder, spec.CastMs);
        builder.Append(",\"lock\":");
        AppendFloat(builder, spec.AnimationLockMs);
        builder.Append(",\"recastGroup\":");
        AppendNumber(builder, spec.RecastGroup is { } group ? group : -1);
        builder.Append(",\"level\":");
        AppendNumber(builder, spec.Level);
        builder.Append(",\"replacementMinLevel\":");
        AppendNumber(builder, spec.ReplacementMinLevel);
        builder.Append(",\"potency\":");
        AppendFloat(builder, spec.Potency);

        builder.Append(",\"preconditions\":");
        AppendConditions(builder, spec.Preconditions);
        builder.Append(",\"appliedStatuses\":");
        AppendStatuses(builder, spec.AppliedStatuses);
        builder.Append(",\"gaugeEffects\":");
        AppendGaugeEffects(builder, spec.GaugeEffects);
        builder.Append(",\"consumedStatuses\":");
        AppendConsumed(builder, spec.ConsumedStatuses);
        builder.Append(",\"consumeOnlyFirstAvailableStatus\":").Append(spec.ConsumeOnlyFirstAvailableStatus ? '1' : '0');
        // 默认值省略，保留既有单体／圆形 profile 的哈希；新形状和范围状态必须参与机制身份。
        if (spec.AoeConeHalfAngleRadians != 0)
        {
            builder.Append(",\"aoeConeHalfAngle\":");
            AppendFloat(builder, spec.AoeConeHalfAngleRadians);
        }
        if (spec.AoeAppliesTargetStatuses)
            builder.Append(",\"aoeAppliesTargetStatuses\":1");
        builder.Append('}');
    }

    private static void AppendConditions(StringBuilder builder, IReadOnlyList<SimulatedSkillCondition>? conditions)
    {
        builder.Append('[');
        if (conditions is not null)
        {
            for (var index = 0; index < conditions.Count; index++)
            {
                if (index > 0)
                    builder.Append(',');
                AppendCondition(builder, conditions[index]);
            }
        }

        builder.Append(']');
    }

    private static void AppendCondition(StringBuilder builder, in SimulatedSkillCondition condition)
    {
        builder.Append('[');
        AppendNumber(builder, (byte)condition.Kind);
        builder.Append(',');
        AppendNumber(builder, condition.StatusId);
        builder.Append(',');
        AppendNumber(builder, (byte)condition.Field.Id);
        builder.Append(',');
        AppendNumber(builder, condition.Value);
        builder.Append(']');
    }

    private static void AppendStatuses(StringBuilder builder, IReadOnlyList<SimulatedAppliedStatus>? statuses)
    {
        // `SimulatedAppliedStatus.Proc`（脚本路由标签）故意不进哈希：它只在声明了 `SimulatedProcScript`
        // 时改变路由，没有脚本时机制走 `ProcPermille` 的概率采样——profile 描述的是缺省口径。
        // 改缺省采样率照样会经 `ProcPermille` 进来。
        // 字段从 `EveryNthUse`（"每第 N 次"的确定性节拍）换成 `ProcPermille`（真概率），
        // `tableHash` 跟着变——这是真实的机制变更，不是哈希实现对不上。旧 profile
        // 判"过期"是对的：它描述的世界已经不存在了。
        builder.Append('[');
        if (statuses is not null)
        {
            for (var index = 0; index < statuses.Count; index++)
            {
                if (index > 0)
                    builder.Append(',');
                var status = statuses[index];
                builder.Append('[');
                AppendNumber(builder, status.StatusId);
                builder.Append(',');
                AppendNumber(builder, status.DurationMs);
                builder.Append(',');
                AppendNumber(builder, status.Stacks);
                builder.Append(',').Append(status.CanDispel ? '1' : '0');
                builder.Append(',').Append(status.Condition is { } condition ? ConditionToken(condition) : "-");
                builder.Append(',');
                AppendFloat(builder, status.Potency);
                builder.Append(',');
                AppendNumber(builder, status.TickIntervalMs);
                builder.Append(',');
                AppendNumber(builder, status.ProcPermille);
                builder.Append(',');
                AppendNumber(builder, (byte)status.Side);
                builder.Append(',');
                AppendNumber(builder, (byte)status.StacksFromGauge.Id);
                builder.Append(',').Append(status.RefreshOnly ? '1' : '0');
                builder.Append(']');
            }
        }

        builder.Append(']');
    }

    // 整数按 invariant 文化写：默认 `int.ToString()` 会跟随当前文化，负号在 `sv-SE` 下是 U+2212，
    // 同一张表在两种文化下就会算出两个哈希。`-1` 是"没有复唱组"的哨兵，负数增量也存在（灵魂之声 -100）。
    private static string ConditionToken(in SimulatedSkillCondition condition) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{(byte)condition.Kind}:{condition.StatusId}:{(byte)condition.Field.Id}:{condition.Value}");

    private static void AppendGaugeEffects(StringBuilder builder, IReadOnlyList<SimulatedGaugeEffect>? effects)
    {
        builder.Append('[');
        if (effects is not null)
        {
            for (var index = 0; index < effects.Count; index++)
            {
                if (index > 0)
                    builder.Append(',');
                var effect = effects[index];
                builder.Append('[');
                AppendNumber(builder, (byte)effect.Kind);
                builder.Append(',');
                AppendNumber(builder, (byte)effect.Field.Id);
                builder.Append(',');
                AppendNumber(builder, effect.Value);
                builder.Append(',');
                AppendNumber(builder, effect.Delta);
                builder.Append(',');
                AppendNumber(builder, effect.DurationMs);
                builder.Append(',').Append(effect.Condition is { } condition ? ConditionToken(condition) : "-");
                if (effect.SuppressRecastAdvance)
                    builder.Append(",1");
                builder.Append(']');
            }
        }

        builder.Append(']');
    }

    private static void AppendConsumed(StringBuilder builder, IReadOnlyList<uint>? consumed)
    {
        builder.Append('[');
        if (consumed is not null)
        {
            for (var index = 0; index < consumed.Count; index++)
            {
                if (index > 0)
                    builder.Append(',');
                AppendNumber(builder, consumed[index]);
            }
        }

        builder.Append(']');
    }

    private static void AppendNumber(StringBuilder builder, long value) =>
        builder.Append(value.ToString(CultureInfo.InvariantCulture));

    // 浮点写 IEEE 位模式：同一份值在任何区域设置/格式化路径下都是同一串十六进制。
    // `-0f` 与 `0f` 语义相同、位模式不同，先归一成 +0，免得一处手滑改出"哈希变了但表没变"。
    private static void AppendFloat(StringBuilder builder, float value)
    {
        if (value == 0f)
            value = 0f;

        builder.Append('"').Append(BitConverter.SingleToInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture)).Append('"');
    }
}
