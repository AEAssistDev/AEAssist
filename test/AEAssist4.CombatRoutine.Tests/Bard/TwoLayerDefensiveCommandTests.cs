using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// **防御类动作的两条入口**：时间轴命令写请求、控制层维护请求窗口。
///
/// <para>
/// 为什么不直接测 resolver：resolver 那一侧已经由 <see cref="TwoLayerDefensiveTests"/> 钉住。
/// 这一组钉的是**命令到控制层那一段**——它是副本轴唯一的拉动方式，写坏了症状是"轴里配了行吟但从来不交"，
/// 而这种缺口在读数上只表现为"防御类零发"，看不出是谁的锅。
/// </para>
/// </summary>
public sealed class TwoLayerDefensiveCommandTests
{
    private const long NowMs = 12_000;

    [Theory]
    [InlineData(nameof(BardAiCommands.Troubadour), BardAction.Troubadour)]
    [InlineData(nameof(BardAiCommands.NaturesMinne), BardAction.NaturesMinne)]
    [InlineData(nameof(BardAiCommands.WardensPaean), BardAction.WardensPaean)]
    [InlineData(nameof(BardAiCommands.ArmsLength), BardAction.ArmsLength)]
    public void TheTimelineCommandWritesARequestIntoTheControlLayer(string commandName, BardAction expected)
    {
        var control = new BardControl();
        var commands = new BardAiCommands(control, null);
        var frame = Frame();

        var result = commandName switch
        {
            nameof(BardAiCommands.Troubadour) => commands.Troubadour(frame, null!),
            nameof(BardAiCommands.NaturesMinne) => commands.NaturesMinne(frame, null!),
            nameof(BardAiCommands.WardensPaean) => commands.WardensPaean(frame, null!),
            nameof(BardAiCommands.ArmsLength) => commands.ArmsLength(frame, null!),
            _ => throw new ArgumentOutOfRangeException(nameof(commandName), commandName, "unknown command"),
        };

        // 命令只记请求，不提交动作：`Completed` 而不是 `Execute`。两层只有一个决策者，
        // 旁路提交会绕开织入预算与动画锁（见 `BardControl.RequestDefensive` 的注释）。
        Assert.Equal(NamedCommandOutcome.Completed, result.Outcome);

        control.Advance(NowMs);
        Assert.True(control.TryTakeRequestedDefensive(NowMs, out var requested));
        Assert.Equal(expected, requested);
    }

    [Fact]
    public void TheRequestExpiresThreeSecondsAfterTheTimelineFires()
    {
        var control = new BardControl();
        var commands = new BardAiCommands(control, null);
        commands.Troubadour(Frame(), null!);

        // 窗口内：认领得到。
        control.Advance(NowMs);
        Assert.True(control.TryTakeRequestedDefensive(NowMs, out _));

        // 窗口外：同一份请求不再有效。三秒比一个 GCD 长、比一次复唱短。
        Assert.False(control.TryTakeRequestedDefensive(NowMs + 3_000, out _));
    }

    [Fact]
    public void TheRotationRegistersAllFourDefensiveCommands()
    {
        // 副本轴里的 command 节点按**名字**派发，名字来自 rotation 声明的集合
        // （`CombatRoutineService` 用它做白名单，`EncounterTimelineLoader` 用它校验轴文件）。
        // 少注册一个的症状是"轴加载时被拒"或"派发到不存在的命令"，两者都只在真机上看得见。
        var rotation = new BardAiRotationEntry().Create(new BardControl(), null);

        // `Rotation` 的声明集合要到 `Freeze()` 之后才可读（与宿主同一条路径：宿主也是先 freeze 再取名字）。
        var names = rotation.Freeze().Commands.Select(command => command.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(nameof(BardAiCommands.Troubadour), names);
        Assert.Contains(nameof(BardAiCommands.NaturesMinne), names);
        Assert.Contains(nameof(BardAiCommands.WardensPaean), names);
        Assert.Contains(nameof(BardAiCommands.ArmsLength), names);

        // 原有的两个手动命令必须还在：它们是热键绑定的目标，丢了热键就成了空操作。
        Assert.Contains(nameof(BardAiCommands.SuppressBurst), names);
        Assert.Contains(nameof(BardAiCommands.SuppressDot), names);
    }

    // 时间轴命令只读 `frame.Header.SampledAtMs`（消费方同一个时基），所以夹具只钉这一格。
    private static ICombatFrame Frame()
    {
        var harness = new HeadlessCombatHarness { NowMs = NowMs };
        ICombatFrame captured = null!;
        Assert.True(harness.Publish(frame => captured = frame));
        return captured;
    }
}

