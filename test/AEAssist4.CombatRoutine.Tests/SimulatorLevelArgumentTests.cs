using AEAssist4.Simulator;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// `--level=N` 是模拟器自己的口子：等级是世界的**真实输入**（`IsUnlocked`/`IsLevelEnough`/`IsReady`
// 都按它判），写坏了不会报错，只会静默走另一条分支——那正是这个模拟器一直在修的那类毛病。
// 所以这一族解析要有测试盯着：它不是"顺手校验一下参数"，是把另一个分支变成不可能。
//
// 真实等级是 1..100。`--level=0` 会给出一个"什么都没解锁"的世界（`--level=50` 少打一个 5 就是这个
// 形状，看起来还像模像样），`--level=255` 同理是笔误——`byte` 收得下不等于它是等级。
public class SimulatorLevelArgumentTests
{
    [Theory]
    [InlineData("--level=1")]      // 真实等级的下界
    [InlineData("--level=50")]
    [InlineData("--level=100")]    // 真实等级的上界
    public void ParsesLevelsInsideTheRealRange(string argument)
    {
        var expected = byte.Parse(argument["--level=".Length..]);
        Assert.Equal((byte?)expected, Program.ParseLevel([argument]));
    }

    // 没有 `--level=` 就是 null = 沿用世界默认的 90 级，**不是** 0。
    [Fact]
    public void MissingLevelMeansNoOverride()
    {
        Assert.Null(Program.ParseLevel(["--bard-smoke"]));
        Assert.Null(Program.ParseLevel([]));
    }

    // 写坏的参数一律当场抛，不静默回落到 90 级、也不静默按一个假的等级跑。
    [Theory]
    [InlineData("--level")]        // 只有开关没有值
    [InlineData("--level=")]       // 值是空的
    [InlineData("--level=abc")]    // 不是数
    [InlineData("--level=-1")]
    [InlineData("--level=0")]      // 一个什么都没解锁的世界
    [InlineData("--level=101")]    // 真实等级只到 100
    [InlineData("--level=255")]    // byte 收得下，但它不是等级
    public void RejectsMalformedOrOutOfRangeLevels(string argument)
    {
        Assert.Throws<ArgumentException>(() => Program.ParseLevel([argument]));
    }

    // `--skill-speed=N` 同样是真实输入：它决定 GCD 复唱（1162 → 2415ms），写坏了不能静默回落到 2500。
    [Theory]
    [InlineData("--skill-speed=1")]
    [InlineData("--skill-speed=420")]
    [InlineData("--skill-speed=1162")]
    [InlineData("--skill-speed=5000")]
    public void ParsesSkillSpeedInsideTheSupportedRange(string argument)
    {
        var expected = uint.Parse(argument["--skill-speed=".Length..]);
        Assert.Equal((uint?)expected, Program.ParseSkillSpeed([argument]));
    }

    [Fact]
    public void MissingSkillSpeedMeansNoOverride()
    {
        Assert.Null(Program.ParseSkillSpeed(["--bard-smoke"]));
        Assert.Null(Program.ParseSkillSpeed([]));
    }

    [Theory]
    [InlineData("--skill-speed")]       // 只有开关没有值
    [InlineData("--skill-speed=")]      // 值是空的
    [InlineData("--skill-speed=abc")]   // 不是数
    [InlineData("--skill-speed=0")]     // 0 不是面板总值
    [InlineData("--skill-speed=5001")]  // 超出支持范围
    public void RejectsMalformedOrOutOfRangeSkillSpeed(string argument)
    {
        Assert.Throws<ArgumentException>(() => Program.ParseSkillSpeed([argument]));
    }

    [Theory]
    [InlineData("--spell-speed=1")]
    [InlineData("--spell-speed=420")]
    [InlineData("--spell-speed=1162")]
    [InlineData("--spell-speed=5000")]
    public void ParsesSpellSpeedInsideTheSupportedRange(string argument)
    {
        var expected = uint.Parse(argument["--spell-speed=".Length..]);
        Assert.Equal((uint?)expected, Program.ParseSpellSpeed([argument]));
    }

    [Fact]
    public void MissingSpellSpeedMeansNoOverride()
    {
        Assert.Null(Program.ParseSpellSpeed(["--bard-smoke"]));
        Assert.Null(Program.ParseSpellSpeed([]));
    }

    [Theory]
    [InlineData("--spell-speed")]
    [InlineData("--spell-speed=")]
    [InlineData("--spell-speed=abc")]
    [InlineData("--spell-speed=0")]
    [InlineData("--spell-speed=5001")]
    public void RejectsMalformedOrOutOfRangeSpellSpeed(string argument)
    {
        Assert.Throws<ArgumentException>(() => Program.ParseSpellSpeed([argument]));
    }

    // `--crit` / `--dh` / `--det`：满级面板副属性。真机读数从 `stats` RPC 抄，写坏了不能静默回落到裸装。
    [Fact]
    public void ParsesCombatStats()
    {
        Assert.Equal((uint?)3_200, Program.ParseStat(["--crit=3200"], "crit"));
        Assert.Equal((uint?)2_000, Program.ParseStat(["--dh=2000"], "dh"));
        Assert.Equal((uint?)3_220, Program.ParseStat(["--det=3220"], "det"));
        Assert.Null(Program.ParseStat([], "crit"));
        Assert.Null(Program.ParseStat(["--bard-smoke"], "dh"));
    }

    [Theory]
    [InlineData("--crit")]
    [InlineData("--crit=")]
    [InlineData("--crit=abc")]
    [InlineData("--crit=0")]
    [InlineData("--crit=10001")]
    [InlineData("--dh=0")]
    [InlineData("--det=10001")]
    public void RejectsMalformedOrOutOfRangeCombatStats(string argument)
    {
        var name = argument.Contains("crit", StringComparison.Ordinal) ? "crit"
            : argument.Contains("dh", StringComparison.Ordinal) ? "dh" : "det";
        Assert.Throws<ArgumentException>(() => Program.ParseStat([argument], name));
    }
}
