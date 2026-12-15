using AEAssist.ACR.BardAI.Core;
using AEAssist.ACR.BardAI.Rules;
using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.Bard;

namespace AEAssist.ACR.BardAI;

/// <summary>诗人控制面与时间轴命名命令：参数化控制、宏命令与防御请求。</summary>
public sealed class BardAiCommands
{
    public const string CommandSuppressBurst = "bard.suppress_burst";
    public const string CommandSuppressDot = "bard.suppress_dot";
    public const string CommandCutSong = "bard.cut_song";
    public const string CommandSetDotMode = "bard.set_dot_mode";
    public const string CommandHoldApex = "bard.hold_apex";
    public const string CommandEmergencyCeasefire = "bard.emergency_ceasefire";
    public const string CommandRestoreDefaults = "bard.restore_defaults";
    public const string CommandPotion = "bard.potion";
    public const string CommandTroubadour = "mit.party.troubadour";
    public const string CommandNaturesMinne = "mit.party.natures_minne";
    public const string CommandWardensPaean = "util.cleanse.wardens_paean";
    public const string CommandArmsLength = "util.anti_kb";
    public const string CommandInterrupt = "util.interrupt";

    private const long DefensiveRequestWindowMs = 3_000;
    private const long PotionRequestWindowMs = 3_000;
    private const long SongCutRequestWindowMs = 3_000;
    private const long DefaultLockSeconds = 60;

    /// <summary>命令规格：<c>bard.cut_song</c>。</summary>
    public static readonly CommandSpec SpecCutSong = new(
        "Flush Pitch Perfect in Wanderer's Minuet if needed and cut to the specified or next song.",
        Category: "song",
        Parameters:
        [
            new CommandParameterSpec(
                "target",
                TimelineValueKind.Utf8String,
                Required: false,
                DefaultValue: TimelineValue.FromUtf8String("next"),
                AllowedValues: ["next", "wm", "mb", "ap"],
                Description: "Target song: next in cycle, wm (Wanderer's Minuet), mb (Mage's Ballad), or ap (Army's Paeon).")
        ],
        UsageExample: "context.InvokeCommand(\"bard.cut_song\", \"target\", TimelineValue.FromUtf8String(\"next\"));");

    /// <summary>命令规格：<c>bard.suppress_burst</c> / <c>SuppressBurst</c>。</summary>
    public static readonly CommandSpec SpecSuppressBurst = new(
        "Temporarily suppress burst cooldowns for the given seconds (defaults to lock_seconds setting).",
        Category: "burst",
        Parameters:
        [
            new CommandParameterSpec(
                "seconds",
                TimelineValueKind.Int64,
                Required: false,
                Description: "Suppression duration in seconds (> 0); defaults to lock_seconds setting.")
        ],
        UsageExample: "context.InvokeCommand(\"bard.suppress_burst\", \"seconds\", TimelineValue.FromInt64(15));");

    /// <summary>命令规格：<c>bard.suppress_dot</c> / <c>SuppressDot</c>。</summary>
    public static readonly CommandSpec SpecSuppressDot = new(
        "Temporarily suppress DoT application and refresh for the given seconds (defaults to lock_seconds setting).",
        Category: "dot",
        Parameters:
        [
            new CommandParameterSpec(
                "seconds",
                TimelineValueKind.Int64,
                Required: false,
                Description: "Suppression duration in seconds (> 0); defaults to lock_seconds setting.")
        ],
        UsageExample: "context.InvokeCommand(\"bard.suppress_dot\", \"seconds\", TimelineValue.FromInt64(15));");

    /// <summary>命令规格：<c>bard.set_dot_mode</c>。</summary>
    public static readonly CommandSpec SpecSetDotMode = new(
        "Set DoT maintenance mode: normal (primary + 2nd target), single (primary only), or off.",
        Category: "dot",
        Parameters:
        [
            new CommandParameterSpec(
                "mode",
                TimelineValueKind.Utf8String,
                Required: true,
                AllowedValues: ["normal", "single", "off"],
                Description: "DoT maintenance mode.")
        ],
        UsageExample: "context.InvokeCommand(\"bard.set_dot_mode\", \"mode\", TimelineValue.FromUtf8String(\"single\"));");

    /// <summary>命令规格：<c>bard.hold_apex</c>。</summary>
    public static readonly CommandSpec SpecHoldApex = new(
        "Override whether Apex Arrow should be held instead of spent.",
        Category: "gauge",
        Parameters:
        [
            new CommandParameterSpec(
                "hold",
                TimelineValueKind.Bool,
                Required: true,
                Description: "True to hold Apex Arrow; false to allow normal spending.")
        ],
        UsageExample: "context.InvokeCommand(\"bard.hold_apex\", \"hold\", TimelineValue.FromBool(true));");

    /// <summary>命令规格：<c>bard.emergency_ceasefire</c>。</summary>
    public static readonly CommandSpec SpecEmergencyCeasefire = new(
        "Composite macro: temporarily suppress both burst and DoT upkeep.",
        Category: "control",
        UsageExample: "context.InvokeCommand(\"bard.emergency_ceasefire\");");

    /// <summary>命令规格：<c>bard.restore_defaults</c>。</summary>
    public static readonly CommandSpec SpecRestoreDefaults = new(
        "Restore default DoT mode and clear temporary suppressions, overrides, and active bans.",
        Category: "control",
        UsageExample: "context.InvokeCommand(\"bard.restore_defaults\");");

    /// <summary>命令规格：<c>bard.potion</c>。</summary>
    public static readonly CommandSpec SpecPotion = new(
        "Request burst potion consumption within the next oGCD weave window.",
        Category: "burst",
        UsageExample: "context.InvokeCommand(\"bard.potion\");");

    /// <summary>命令规格：<c>mit.party.troubadour</c> / <c>Troubadour</c>。</summary>
    public static readonly CommandSpec SpecTroubadour = new(
        "Request Troubadour party mitigation within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.troubadour\");");

    /// <summary>命令规格：<c>mit.party.natures_minne</c> / <c>NaturesMinne</c>。</summary>
    public static readonly CommandSpec SpecNaturesMinne = new(
        "Request Nature's Minne healing boost within the next oGCD weave window.",
        Category: "mitigation",
        UsageExample: "context.InvokeCommand(\"mit.party.natures_minne\");");

    /// <summary>命令规格：<c>util.cleanse.wardens_paean</c> / <c>WardensPaean</c>。</summary>
    public static readonly CommandSpec SpecWardensPaean = new(
        "Request The Warden's Paean cleanse/ward within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.cleanse.wardens_paean\");");

    /// <summary>命令规格：<c>util.anti_kb</c> / <c>ArmsLength</c>。</summary>
    public static readonly CommandSpec SpecArmsLength = new(
        "Request Arm's Length knockback immunity within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.anti_kb\");");

    /// <summary>命令规格：<c>util.interrupt</c> / <c>HeadGraze</c>。</summary>
    public static readonly CommandSpec SpecInterrupt = new(
        "Interrupt the current or nearest interruptible hostile cast with Head Graze within the next oGCD weave window.",
        Category: "utility",
        UsageExample: "context.InvokeCommand(\"util.interrupt\");");

    private readonly BardControl _control;
    private readonly ICombatRoutineHostAbilities? _host;

    /// <summary>构造命令处理器；<paramref name="host"/> 为 null 时跳过聊天/日志输出。</summary>
    public BardAiCommands(BardControl control, ICombatRoutineHostAbilities? host)
    {
        _control = control;
        _host = host;
    }

    /// <summary>热键/时间轴命令：临时抑制爆发（支持可选参数 <c>seconds</c>，缺省取设置时长）。</summary>
    public NamedCommandResult SuppressBurst(ICombatFrame frame, INamedCommandContext context)
    {
        if (frame.Header.RuntimeSessionId == 0)
            return NamedCommandResult.Rejected;

        if (!TryReadSecondsOrLockSetting(context, out var seconds))
            return NamedCommandResult.Rejected;

        _control.SuppressBurst(seconds * 1_000, frame.Header.SampledAtMs);
        _host?.Chat.Print($"ai.bard: burst suppressed for {seconds}s");
        return NamedCommandResult.SuppressBurstFor(seconds * 1_000);
    }

    /// <summary>热键/时间轴命令：临时抑制 DoT 维持（支持可选参数 <c>seconds</c>，缺省取设置时长）。</summary>
    public NamedCommandResult SuppressDot(ICombatFrame frame, INamedCommandContext context)
    {
        if (!TryReadSecondsOrLockSetting(context, out var seconds))
            return NamedCommandResult.Rejected;

        _control.SuppressDot(seconds * 1_000, frame.Header.SampledAtMs);
        _host?.Chat.Print($"ai.bard: dots suppressed for {seconds}s");
        _host?.Log.Info($"manual suppression: dots {seconds}s");
        return NamedCommandResult.Completed;
    }

    /// <summary>热键/时间轴命令：在放浪神中按需先泄完美音调，再切至指定或下一首战歌。</summary>
    public NamedCommandResult CutSong(ICombatFrame frame, INamedCommandContext context)
    {
        var targetName = "next";
        if (context.TryGetArgument("target", out var targetArg))
        {
            if (targetArg.Kind != TimelineValueKind.Utf8String || string.IsNullOrWhiteSpace(targetArg.Utf8String))
                return NamedCommandResult.Rejected;
            targetName = targetArg.Utf8String;
        }

        BardSong targetSong;
        switch (targetName)
        {
            case "next":
                targetSong = BardSong.None;
                break;
            case "wm":
                targetSong = BardSong.WanderersMinuet;
                break;
            case "mb":
                targetSong = BardSong.MagesBallad;
                break;
            case "ap":
                targetSong = BardSong.ArmysPaeon;
                break;
            default:
                return NamedCommandResult.Rejected;
        }

        var currentSong = frame.JobGauge?.Bard?.ActiveSong ?? BardSong.None;
        _control.RequestSongCut(targetSong, currentSong, SongCutRequestWindowMs, frame.Header.SampledAtMs);
        _host?.Log.Info($"song cut requested: target={targetName}");
        return NamedCommandResult.Completed;
    }

    /// <summary>时间轴命令：设置 DoT 维护模式（<c>normal</c> / <c>single</c> / <c>off</c>）。</summary>
    public NamedCommandResult SetDotMode(ICombatFrame frame, INamedCommandContext context)
    {
        if (!context.TryGetArgument("mode", out var modeArg)
            || modeArg.Kind != TimelineValueKind.Utf8String
            || string.IsNullOrWhiteSpace(modeArg.Utf8String))
        {
            return NamedCommandResult.Rejected;
        }

        BardDotMode mode;
        switch (modeArg.Utf8String)
        {
            case "normal":
                mode = BardDotMode.Normal;
                break;
            case "single":
                mode = BardDotMode.Single;
                break;
            case "off":
                mode = BardDotMode.Off;
                break;
            default:
                return NamedCommandResult.Rejected;
        }

        _control.SetDotMode(mode);
        _host?.Log.Info($"dot mode set: {modeArg.Utf8String}");
        return NamedCommandResult.Completed;
    }

    /// <summary>时间轴命令：覆盖留绝峰开关（参数 <c>hold: bool</c>）。</summary>
    public NamedCommandResult HoldApex(ICombatFrame frame, INamedCommandContext context)
    {
        if (!context.TryGetArgument("hold", out var holdArg) || holdArg.Kind != TimelineValueKind.Bool)
            return NamedCommandResult.Rejected;

        _control.SetHoldApexOverride(holdArg.Bool);
        _host?.Log.Info($"hold apex override: {holdArg.Bool}");
        return NamedCommandResult.Completed;
    }

    /// <summary>宏命令：紧急停火（一键同时抑制爆发与 DoT 维持）。</summary>
    public NamedCommandResult EmergencyCeasefire(ICombatFrame frame, INamedCommandContext context)
    {
        if (!TryReadSecondsOrLockSetting(context, out var seconds))
            return NamedCommandResult.Rejected;

        var durationMs = seconds * 1_000;
        _control.SuppressBurst(durationMs, frame.Header.SampledAtMs);
        _control.SuppressDot(durationMs, frame.Header.SampledAtMs);
        _host?.Chat.Print($"ai.bard: emergency ceasefire for {seconds}s");
        _host?.Log.Info($"emergency ceasefire: {seconds}s");

        return frame.Header.RuntimeSessionId != 0
            ? NamedCommandResult.SuppressBurstFor(durationMs)
            : NamedCommandResult.Completed;
    }

    /// <summary>宏命令：恢复默认控制（恢复 DoT 模式并清空限时抑制、覆盖与禁用）。</summary>
    public NamedCommandResult RestoreDefaults(ICombatFrame frame, INamedCommandContext context)
    {
        _control.RestoreDefaults();
        _host?.Chat.Print("ai.bard: defaults restored");
        _host?.Log.Info("defaults restored via command");
        return NamedCommandResult.Completed;
    }

    /// <summary>热键/时间轴命令：请求在下一可用能力技窗口喝爆发药。</summary>
    public NamedCommandResult Potion(ICombatFrame frame, INamedCommandContext context)
    {
        _control.RequestPotion(PotionRequestWindowMs, frame.Header.SampledAtMs);
        _host?.Log.Info("manual potion requested");
        return NamedCommandResult.Completed;
    }

    /// <summary>宿主自动减伤回调转发至防御规则层。</summary>
    internal static MitigationAction? SelectMitigation(
        ICombatFrame frame,
        ICallbackContext context,
        MitigationRequest request) =>
        BardDefensiveRules.SelectMitigation(frame, context, request);

    /// <summary>时间轴/热键命令：立即请求执行行吟。</summary>
    public NamedCommandResult Troubadour(ICombatFrame frame, INamedCommandContext context) =>
        ExecuteDefensive(frame, BardAction.Troubadour, ActionTarget.Self);

    /// <summary>时间轴/热键命令：立即请求执行大地神的抒情恋歌。</summary>
    public NamedCommandResult NaturesMinne(ICombatFrame frame, INamedCommandContext context) =>
        ExecuteDefensive(frame, BardAction.NaturesMinne, ActionTarget.Self);

    /// <summary>时间轴/热键命令：立即请求执行光阴神的礼赞凯歌（优先净化可达队友的可驱散减益，否则回退自身）。</summary>
    public NamedCommandResult WardensPaean(ICombatFrame frame, INamedCommandContext context) =>
        ExecuteDefensive(frame, BardAction.WardensPaean, BardDefensiveRules.SelectWardensPaeanTarget(frame));

    /// <summary>时间轴/热键命令：立即请求执行亲疏自行。</summary>
    public NamedCommandResult ArmsLength(ICombatFrame frame, INamedCommandContext context) =>
        ExecuteDefensive(frame, BardAction.ArmsLength, ActionTarget.Self);

    /// <summary>时间轴/热键命令：立即打断当前或最近的可打断敌对读条（伤头）。</summary>
    public NamedCommandResult Interrupt(ICombatFrame frame, INamedCommandContext context)
    {
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 100, 100, out _)
            || InterruptQuery.TryInterrupt(
                frame,
                BardActions.EntryOf(BardAction.HeadGraze),
                BardTargetAnalyzer.WeaponRangeYalms) is not { Outcome: ResolverOutcome.Execute } interrupt)
        {
            return NamedCommandResult.Rejected;
        }

        _host?.Log.Info($"interrupt command: {interrupt.Intent.ActionKey.Value}");
        return NamedCommandResult.Execute(interrupt.Intent);
    }

    private NamedCommandResult ExecuteDefensive(ICombatFrame frame, BardAction action, ActionTarget target)
    {
        _control.ClearDefensiveRequest();
        ref readonly var entry = ref BardActions.EntryOf(action);
        if (!RoutineGuard.TryActiveLevel(frame, JobId.Bard, 100, 100, out _)
            || !ActionReadyQuery.IsOffCooldownForCommand(frame, entry))
        {
            return NamedCommandResult.Rejected;
        }

        _host?.Log.Info($"defensive command: {entry.Key.Value}");
        return NamedCommandResult.Execute(IntentBuild.Ogcd(entry.Key, target: target).Intent with { AllowIdleOgcd = true });
    }

    private static bool TryReadSecondsOrLockSetting(INamedCommandContext context, out long seconds)
    {
        if (context.TryGetArgument("seconds", out var secArg))
        {
            if (secArg.TryAsInt64(out var intSec))
            {
                seconds = intSec;
                return seconds > 0;
            }

            if (secArg.Kind == TimelineValueKind.FiniteDouble && double.IsFinite(secArg.FiniteDouble))
            {
                seconds = (long)Math.Round(secArg.FiniteDouble);
                return seconds > 0;
            }

            seconds = 0;
            return false;
        }

        if (context.TryGetSetting(BardAiSettings.LockSeconds, out var setting)
            && setting.Kind == SettingValueKind.FiniteDouble
            && double.IsFinite(setting.Number))
        {
            seconds = Math.Max(1L, (long)Math.Round(setting.Number));
            return true;
        }

        seconds = DefaultLockSeconds;
        return true;
    }
}
