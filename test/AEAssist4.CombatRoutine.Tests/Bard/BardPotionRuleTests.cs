using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Contracts;

using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 爆发药硬规则（`BardPotionRule`）的判据矩阵。
///
/// <para>
/// 用户 2026-11-08 第 3 条：玩家配了爆发药就该进循环。药没有威力、不在 `BardAction` 决策域里，
/// 只能由硬规则接管，所以这里逐条钉住：没配药绝不喝、不在爆发窗绝不喝、双团辅只剩尾巴也不喝，
/// 而"猛者刚落地、双团辅还没开"这一格必须喝。
/// </para>
/// </summary>
public sealed class BardPotionRuleTests
{
    /// <summary>双团辅开出来之后、还剩 12 秒 → 喝；只剩 5 秒的尾巴 → 不喝（喝了也只覆盖个位数 GCD）。</summary>
    [Fact]
    public void ItDrinksRightAfterThePartyBuffsOpen()
    {
        Assert.True(BardPotionRule.ShouldDrink(State(ragingMs: 15_000, battleVoiceMs: 12_000), Configured()));
        Assert.False(BardPotionRule.ShouldDrink(State(ragingMs: 5_000, battleVoiceMs: 5_000), Configured()));
    }

    /// <summary>
    /// 双团辅还没开 → 不喝：那一格的两个插槽要留给战斗之声 + 光明神，药抢一个就会把双团辅推后一个 GCD。
    /// </summary>
    [Fact]
    public void ItNeverStealsTheWeaveSlotFromThePartyBuffs()
    {
        Assert.False(BardPotionRule.ShouldDrink(State(ragingMs: 18_000, battleVoiceMs: 0), Configured()));
    }

    /// <summary>猛者没落地 → 不在爆发窗，不喝。</summary>
    [Fact]
    public void OutsideTheBurstWindowItNeverDrinks()
    {
        Assert.False(BardPotionRule.ShouldDrink(State(ragingMs: 0, battleVoiceMs: 0), Configured()));
    }

    /// <summary>玩家没配药（宿主解析不出物品 id）→ 一律不喝，这就是开关。</summary>
    [Fact]
    public void WithoutAConfiguredPotionItNeverDrinks()
    {
        var unconfigured = Configured() with { ResolvedId = null };
        Assert.False(BardPotionRule.IsConfigured(unconfigured));
        Assert.False(BardPotionRule.ShouldDrink(State(ragingMs: 18_000, battleVoiceMs: 0), unconfigured));

        // 配了但不在背包里 / 还在复唱里 → 同样不喝。
        Assert.False(BardPotionRule.ShouldDrink(State(ragingMs: 18_000, battleVoiceMs: 0), Configured() with { IsUnlocked = false }));
        Assert.False(BardPotionRule.ShouldDrink(State(ragingMs: 18_000, battleVoiceMs: 0), Configured() with { IsUsable = false }));
        Assert.False(BardPotionRule.ShouldDrink(State(ragingMs: 18_000, battleVoiceMs: 0), null));
    }

    /// <summary>药效还在、或者人已经死了 → 不喝。</summary>
    [Fact]
    public void AMedicatedOrDeadPlayerDoesNotDrink()
    {
        Assert.False(BardPotionRule.ShouldDrink(State(ragingMs: 18_000, battleVoiceMs: 0, potionBuff: true), Configured()));
        Assert.False(BardPotionRule.ShouldDrink(State(ragingMs: 18_000, battleVoiceMs: 0, dead: true), Configured()));
    }

    private static ActionStateSnapshot Configured() =>
        new(new ActionCatalogKey("potion"), Availability.Available, CanonicalId: 0, ResolvedId: 49_235,
            IsUnlocked: true, IsUsable: true, CooldownDurationMs: 270_000, CooldownRemainingMs: 0,
            CurrentCharges: null, MaximumCharges: null, NextChargeRemainingMs: null, CastTimeMs: null,
            AnimationLockMs: null, RecastGroup: null, RangeYalms: null, TargetCompatibility: ActionTargetCompatibility.Self);

    private static BardState State(long ragingMs, long battleVoiceMs, bool potionBuff = false, bool dead = false) =>
        new(
            NowMs: 0,
            ElapsedMs: 0,
            Song: BardSong.None,
            SongRemainingMs: 0,
            Repertoire: 0,
            SoulVoice: 0,
            CodaCount: 0,
            CausticRemainingMs: 30_000,
            StormRemainingMs: 30_000,
            RagingRemainingMs: ragingMs,
            BattleVoiceRemainingMs: battleVoiceMs,
            // 双团辅同窗：药只在"战斗之声 + 光明神都已落地"之后才喝，所以这里跟着 BV 一起给。
            RadiantFinaleRemainingMs: battleVoiceMs,
            RadiantFinaleStacks: 0,
            HasHawksEye: false,
            HasBarrage: false,
            HasBlastReady: false,
            HasResonantReady: false,
            HasEncoreReady: false,
            EncoreStacks: 0,
            HostileCount: 1,
            Threat: 0,
            PlayerHpPercent: 100,
            PartyMinHpPercent: 100,
            GcdRemainingMs: 0,
            RemainingWeaveCapacity: 2,
            InCombat: true)
        {
            HasPotionBuff = potionBuff,
            IsDead = dead,
        };
}
