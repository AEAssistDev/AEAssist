using AEAssist.ACR.BardAI.Ai;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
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

    /// <summary>
    /// 建立 rotation，**先把值模型产物装起来**，再把模型交给 rotation 当它估值的来源。
    ///
    /// <para>
    /// 顺序是判据的一部分：装载失败要在<b>做出任何决策之前</b>抛出，否则 ACR 会先跑起来、
    /// 再在某帧里第一次用到模型时炸掉——那时读数已经混进了半场。
    /// 见 <see cref="BardModelBundleResource"/> 的说明。
    /// </para>
    /// <para>
    /// 模型从这里一路传到 <c>BardPlannerBridge.EstimateReturnToGo</c>：包入口装载 →
    /// rotation → <see cref="BardPolicyOptions.ValueModel"/> → bridge。
    /// **但只有认证产物才真的进估值**：装载成功回答"这个文件读得成一份模型"，
    /// 不回答"它够不够格当生产估值来源"（计划 §7b.1 的 dev/cert 两层）。
    /// 未认证时仍然装载、仍然校验——那样"坏产物让 ACR 起不来"这条判据照样成立，
    /// 而"模型还不够好"不会被伪装成插件故障。
    /// </para>
    /// <para>
    /// 注意它<b>不影响合法性</b>：模型只替换"离视界还远的地方值多少"，
    /// `IsLegal`、候选域、搜索预算都不读它。所以"装了模型 vs 没装"这两个配置
    /// 出的方案可能不同，但**都不会交出非法动作**。
    /// </para>
    /// </summary>
    public Rotation CreateRotation(RotationId rotationId)
    {
        if (rotationId.Value != BardAiRotationEntry.RotationId)
            throw new ArgumentOutOfRangeException(nameof(rotationId));
        var kernel = new BardPlanningKernel(long.MaxValue);
        var model = BardModelBundleResource.Load(kernel.CreateStart());
        BardModelBundleResource.RequireConsistentTopology(model);
        // 候选级先验：与值模型不同，它没有 certification 档位，采纳依据是配对读数
        // （32 seed +0.95 %、留出 64 seed +0.69 %，两次 CI 下界都为正）。产物坏就让装配失败。
        var prior = BardCandidatePriorResource.Load();
        return new BardAiRotationEntry().Create(
            _control,
            _host,
            BardModelBundleResource.IsUsableForProduction(model) ? model : null,
            prior);
    }

    /// <summary>会话开始：留下宿主能力门面，供热键命令输出提示。</summary>
    public void Start(ICombatRoutineHostAbilities host) => _host = host;

    /// <summary>会话结束：丢掉门面（宿主随后会卸载 ALC，留着也没法用）。</summary>
    public void Stop() => _host = null;
}
