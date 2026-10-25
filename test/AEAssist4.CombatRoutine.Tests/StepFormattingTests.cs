using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `UiControl.Step` 必须真的有读者。
//
// 它曾经是死字段：`DrawInteger` 硬编码拖动速度 1f、`DrawSlider` 用的是没有步进的 SliderFloat，
// 于是作者写的 `step: 1_000`（爆发保留那类毫秒设置）一格一格拖也走不完。Drag 控件本身在无头
// 进程里调不了（没有 ImGui context 就是进程级访问违例），所以把"速度/格式串"抽成纯函数来钉。
public sealed class StepFormattingTests
{
    private static UiControl Slider(double min, double max, double step)
        => new("x", "x", UiControlKind.Slider, SettingValue.FromFiniteDouble(min), Minimum: min, Maximum: max, Step: step);

    private static UiControl Integer(double min, double max, double step)
        => new("x", "x", UiControlKind.Integer, SettingValue.FromInt64((long)min), Minimum: min, Maximum: max, Step: step);

    [Fact]
    public void ADeclaredStepBecomesTheDragSpeed()
    {
        // 三首歌的时长：10..45 秒、步长 0.1。
        Assert.Equal(0.1f, AcrComponentRenderer.SliderSpeed(Slider(10, 45, 0.1)));
        // 爆发保留：0..30 秒、步长 1。
        Assert.Equal(1f, AcrComponentRenderer.SliderSpeed(Slider(0, 30, 1)));
    }

    [Fact]
    public void WithoutAStepTheSliderFallsBackToOnePercentOfItsRange()
    {
        // 没声明步长时的兜底：范围 35 秒 → 0.35 秒一格（不是 1 单位一格）。
        Assert.Equal(0.35f, AcrComponentRenderer.SliderSpeed(Slider(10, 45, 0)), 3);
        // 退化范围（min == max）也不能给出 0 或负速度：ImGui 的速度为 0 时拖不动。
        Assert.True(AcrComponentRenderer.SliderSpeed(Slider(5, 5, 0)) > 0);
    }

    [Fact]
    public void IntegerControlsNeverDragFasterThanOneUnitPerPixel()
    {
        // 毫秒类设置的步长是 1000，整数控件必须换成 1000 的速度；没声明时至少 1。
        Assert.Equal(1_000f, AcrComponentRenderer.IntegerSpeed(Integer(0, 30_000, 1_000)));
        Assert.Equal(1f, AcrComponentRenderer.IntegerSpeed(Integer(0, 8, 0)));
    }

    [Theory]
    [InlineData(1, "%.0f")]      // 步长 1：整数显示
    [InlineData(1_000, "%.0f")]
    [InlineData(0.1, "%.1f")]    // 步长 0.1：一位小数
    [InlineData(0.5, "%.1f")]
    [InlineData(0.01, "%.2f")]   // 更细的步长：两位
    [InlineData(0, "%.2f")]      // 没声明步长：按浮点显示，不假装是整数
    public void TheFormatFollowsTheStep(double step, string expected)
        => Assert.Equal(expected, AcrComponentRenderer.DragFormat(step));
}
