using AEAssist.ACR.BardAI.Ai;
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
            "AI Bard (two-layer)",
            "AEAssist4",
            [JobId.Bard],
            MinLevel: 100,
            MaxLevel: 100)
    ];

    public Rotation CreateRotation(RotationId rotationId) =>
        rotationId.Value == BardAiRotationEntry.RotationId
            ? new BardAiRotationEntry().Create(_control, _host)
            : throw new ArgumentOutOfRangeException(nameof(rotationId));

    /// <summary>会话开始：留下宿主能力门面，供热键命令输出提示。</summary>
    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    /// <summary>会话结束：丢掉门面（宿主随后会卸载 ALC，留着也没法用）。</summary>
    public void Stop() => _host = null;
}
