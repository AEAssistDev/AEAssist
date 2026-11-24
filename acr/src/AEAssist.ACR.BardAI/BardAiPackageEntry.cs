using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.CombatRoutine.Contracts;

[assembly: CombatRoutinePackage("AEAssist.ACR.BardAI")]

namespace AEAssist.ACR.BardAI;

/// <summary>
/// AI 诗人 ACR 包入口，一个 DLL 只有这一个 <see cref="IRoutinePackage"/>；只对满级（100）负责，
/// 动作表直接声明 100 级形态，不做低等级替换链。
/// 实现 <see cref="ICombatRoutinePackageHost"/> 只为给热键命令聊天反馈；控制状态放在入口上，
/// rotation 重建后按下的开关还在。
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
    /// 建立 rotation，把控制面与宿主能力交出去。装配不装载模型：策略由宿主侧
    /// <c>IPolicyProvider</c> 注入，包内不持有策略数据。
    /// </summary>
    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value != BardAiRotationEntry.RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));
        return new BardAiRotationEntry().Create(_control, _host);
    }

    /// <summary>会话开始：留下宿主能力门面，供热键命令输出提示。</summary>
    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    /// <summary>会话结束：丢掉门面。</summary>
    public void Stop() => _host = null;
}
