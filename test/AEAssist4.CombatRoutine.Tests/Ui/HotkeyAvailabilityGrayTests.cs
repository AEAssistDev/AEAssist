using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.MemApi;
using AEAssist4.Jobs.Astrologian;
using AEAssist4.Jobs.Dragoon;
using AEAssist4.Jobs.Paladin;
using AEAssist4.Jobs.Scholar;
using AEAssist4.Jobs.WhiteMage;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 热键窗格除独立冷却外的置灰判据：动作未解锁、等级不足或使用条件不满足都视为不可用。
// 这里只测纯函数，不触碰 ImGui 与游戏内存。
public sealed class HotkeyAvailabilityGrayTests
{
    [Theory]
    [InlineData(false, true, true)]    // 等级不足（含等级同步）
    [InlineData(true, false, true)]    // 资源/连击/状态等条件不满足（含未解锁）
    [InlineData(false, false, true)]   // 两项都不满足
    [InlineData(true, true, false)]    // 两项都满足：动作可用
    public void ActionIsUnavailableWhenAnyGateFails(bool levelEnough, bool useConditionsMet, bool expected)
        => Assert.Equal(expected, RotationOverlayRenderer.IsHotkeyActionUnavailable(levelEnough, useConditionsMet));

    [Theory]
    [InlineData(false, false, false)] // 无冷却、动作可用：不灰
    [InlineData(true, false, true)]   // 独立冷却：灰
    [InlineData(false, true, true)]   // 动作不可用：灰
    [InlineData(true, true, true)]    // 冷却叠加动作不可用：仍灰
    public void IconIsUnavailableOnCooldownOrUnavailableAction(bool coolingDown, bool actionUnavailable, bool expected)
        => Assert.Equal(expected, RotationOverlayRenderer.IsHotkeyIconUnavailable(coolingDown, actionUnavailable));

    // 友方/倒地队友由命令自动选人，地面技能由命令按玩家位置放置：图标可用性不按当前目标的原生判定。
    [Theory]
    [InlineData(ActionTargetCompatibility.Friendly, true)]
    [InlineData(ActionTargetCompatibility.DeadPartyMember, true)]
    [InlineData(ActionTargetCompatibility.Ground, true)]
    [InlineData(ActionTargetCompatibility.Hostile, false)]
    [InlineData(ActionTargetCompatibility.Self, false)]
    [InlineData(ActionTargetCompatibility.Any, false)]
    public void TargetDependentCompatibilityIsClassified(ActionTargetCompatibility compatibility, bool expected)
        => Assert.Equal(expected, RotationOverlayRenderer.IsTargetAgnosticHotkey(compatibility));

    [Fact]
    public void MissingCompatibilityFallsBackToTargetDependentJudgement()
        => Assert.False(RotationOverlayRenderer.IsTargetAgnosticHotkey(null));

    [Fact]
    public void TargetCompatibilityResolvesFromCatalogByCanonicalId()
    {
        var catalog = new ActionCatalog(
        [
            new ActionCatalogEntry(new("friendly"), ActionKind.Ogcd, 123, ActionTargetCompatibility.Friendly, false),
            new ActionCatalogEntry(new("hostile"), ActionKind.Ogcd, 456, ActionTargetCompatibility.Hostile, false),
        ]);

        Assert.Equal(ActionTargetCompatibility.Friendly, HotkeyIconResolver.TargetCompatibilityFor(catalog, 123));
        Assert.Equal(ActionTargetCompatibility.Hostile, HotkeyIconResolver.TargetCompatibilityFor(catalog, 456));
        Assert.Null(HotkeyIconResolver.TargetCompatibilityFor(catalog, 999));
        Assert.Null(HotkeyIconResolver.TargetCompatibilityFor(catalog, 0));
    }

    // 未在动作目录中声明的自定义技能热键，用游戏动作表的目标标记补出同一套兼容类别。
    [Fact]
    public void TargetInfoMapsToCompatibilityForCustomHotkeys()
    {
        Assert.Equal(ActionTargetCompatibility.Ground, HotkeyIconResolver.CompatibilityFromTargetInfo(Info(targetArea: true)));
        Assert.Equal(ActionTargetCompatibility.DeadPartyMember, HotkeyIconResolver.CompatibilityFromTargetInfo(Info(dead: true)));
        Assert.Equal(ActionTargetCompatibility.Friendly, HotkeyIconResolver.CompatibilityFromTargetInfo(Info(party: true, ally: true)));
        Assert.Equal(ActionTargetCompatibility.Hostile, HotkeyIconResolver.CompatibilityFromTargetInfo(Info(hostile: true)));
        Assert.Equal(ActionTargetCompatibility.Self, HotkeyIconResolver.CompatibilityFromTargetInfo(Info(self: true)));
        Assert.Null(HotkeyIconResolver.CompatibilityFromTargetInfo(new ActionTargetInfo(false, false, false, false, false, false, false)));

        static ActionTargetInfo Info(bool targetArea = false, bool self = false, bool hostile = false,
            bool party = false, bool ally = false, bool dead = false)
            => new(false, targetArea, self, hostile, party, ally, dead);
    }

    // 各职业实际动作目录里的目标兼容类别保持不变：友方/地面类热键走不依赖目标的判定。
    [Fact]
    public void RepresentativeJobHotkeyActionsKeepExpectedCompatibility()
    {
        static ActionTargetCompatibility? Resolve(ActionCatalog catalog, ActionCatalogEntry entry)
            => HotkeyIconResolver.TargetCompatibilityFor(catalog, entry.CanonicalId);

        Assert.Equal(ActionTargetCompatibility.Friendly, Resolve(WhiteMageActions.Catalog, WhiteMageActions.Benison));
        Assert.Equal(ActionTargetCompatibility.Friendly, Resolve(AstrologianActions.Catalog, AstrologianActions.Exaltation));
        Assert.Equal(ActionTargetCompatibility.Friendly, Resolve(ScholarActions.Catalog, ScholarActions.Excogitation));
        Assert.Equal(ActionTargetCompatibility.Friendly, Resolve(ScholarActions.Catalog, ScholarActions.Protraction));
        Assert.Equal(ActionTargetCompatibility.Friendly, Resolve(PaladinActions.Catalog, PaladinActions.Shirk));
        Assert.Equal(ActionTargetCompatibility.Ground, Resolve(ScholarActions.Catalog, ScholarActions.SacredSoil));
        Assert.Equal(ActionTargetCompatibility.Ground, Resolve(WhiteMageActions.Catalog, WhiteMageActions.Bell));
        Assert.Equal(ActionTargetCompatibility.Hostile, Resolve(DragoonActions.Catalog, DragoonActions.Feint));
        Assert.Equal(ActionTargetCompatibility.Self, Resolve(DragoonActions.Catalog, DragoonActions.TrueNorth));
    }
}
