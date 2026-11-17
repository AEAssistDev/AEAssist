using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Contracts;

[assembly: CombatRoutinePackage("AEAssist.ACR.BardAI")]

namespace AEAssist.ACR.BardAI;

/// <summary>
/// AI 训练出来的诗人 ACR 包入口。一个 DLL 只有这一个 <see cref="IRoutinePackage"/>。
/// 第一阶段只对满级（100）负责：动作表直接声明 100 级形态，不做低等级替换链。
/// 实现 <see cref="ICombatRoutinePackageHost"/> 只为一件事：热键命令要给玩家聊天反馈
/// （"爆发已停 60 秒"）——没有提示，玩家不知道按键有没有生效。控制状态放在入口上而不是
/// rotation 里，所以重载/重建 rotation 之后按下的开关还在。
/// </summary>
public sealed class BardAiPackageEntry : IRoutinePackage, ICombatRoutinePackageHost
{
    private readonly BardControl _control = new();
    private ICombatRoutineHostAbilities? _host;

    public PackageId PackageId => new("AEAssist.ACR.BardAI");

    public IReadOnlyList<RotationInfo> GetRotations() =>
    [
        new(
            new RotationId(BardAiRotationEntry.RotationId),
            "AI Bard",
            "AEAssist4",
            [JobId.Bard],
            MinLevel: 100,
            MaxLevel: 100)
    ];

    /// <summary>
    /// 建立 rotation：把控制面与宿主能力交给 rotation。
    ///
    /// <para>
    /// 装配不做任何模型装载：决策层只有"目录候选 + 约束集 + 即时威力收益"这一条路，
    /// 没有需要先读盘再校验的产物，所以不存在"跑起来之后第一次决策才发现坏产物"的窗口。
    /// 显式策略由宿主侧的 <c>IPolicyProvider</c> 注入（训练器实现），包内不持有策略数据。
    /// </para>
    /// </summary>
    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value != BardAiRotationEntry.RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));
        return new BardAiRotationEntry().Create(_control, _host);
    }

    /// <summary>会话开始：留下宿主能力门面，供热键命令输出提示。</summary>
    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    /// <summary>会话结束：丢掉门面（宿主随后会卸载 ALC，留着也没法用）。</summary>
    public void Stop() => _host = null;
}

