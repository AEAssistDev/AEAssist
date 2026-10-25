using AEAssist4.Simulator;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 模拟器命令行**模式**的解析与互斥。三种模式（`--bard-smoke` / `--combat-smoke` / `--combat-run`）
// 驱动的是同一个 rotation，同帧交错会互相改状态，跑出一条看着像产品 bug 的红——所以"任意两个都不许并存"
// 是一条不变量，而它有测试盯着，不是靠 `if` 写对一次。
public class SimulatorArgumentTests
{
    [Theory]
    [InlineData("--bard-smoke", SimulatorMode.BardSmoke)]
    [InlineData("--combat-smoke", SimulatorMode.CombatSmoke)]
    [InlineData("--combat-run", SimulatorMode.CombatRun)]
    public void ParsesEachModeOnItsOwn(string argument, SimulatorMode expected)
        => Assert.Equal(expected, Program.ParseMode([argument]));

    // 同一个开关写两遍不算冲突（`args.Contains` 本来就是这个语义），仍然解析成那一个模式。
    [Fact]
    public void RepeatingTheSameSwitchIsNotAConflict()
        => Assert.Equal(SimulatorMode.CombatRun, Program.ParseMode(["--combat-run", "--combat-run"]));

    // **任意两个**都不许并存。三种组合逐条钉住：只挡其中一对的写法会在加第四个模式时静默失效。
    [Theory]
    [InlineData("--bard-smoke", "--combat-smoke")]
    [InlineData("--combat-smoke", "--combat-run")]
    [InlineData("--bard-smoke", "--combat-run")]
    public void AnyTwoModesAreRejected(string first, string second)
    {
        var error = Assert.Throws<ArgumentException>(() => Program.ParseMode([first, second]));
        // 消息要能看出是哪两个开关打架了——"模式冲突"这种笼统说法在 CI 里等于要人再读一遍源码。
        Assert.Contains(first, error.Message);
        Assert.Contains(second, error.Message);
    }

    // 没有模式开关 = 交互模式（`--smoke` 与 `--level=N` 都不算模式）。
    [Fact]
    public void NoModeSwitchMeansInteractive()
        => Assert.Equal(SimulatorMode.None, Program.ParseMode(["--smoke", "--level=50"]));

    // 大小写不敏感，与既有的 `ParseLevel` / `Contains(..., OrdinalIgnoreCase)` 同口径。
    [Fact]
    public void ModeSwitchesAreCaseInsensitive()
        => Assert.Equal(SimulatorMode.CombatRun, Program.ParseMode(["--COMBAT-RUN"]));
}
