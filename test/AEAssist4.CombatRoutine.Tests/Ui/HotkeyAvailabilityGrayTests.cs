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
}
