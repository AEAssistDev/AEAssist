namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 进程级 AoE 口径：由命令行 <c>--aoe=single|excluded</c> 在 <see cref="CliOptions.Parse"/> 时设定，默认 <see cref="AoeHandling.SingleTargetUniform"/>。
/// 训练器每进程只跑一条命令，故用静态值，与 <see cref="TrainingWorld.Configure"/> 同一套做法；
/// 测试需要显式口径时直接传 <see cref="AoeHandling"/> 参数，不依赖这里的全局值。
/// </summary>
public static class AoeHandlingScope
{
    private static AoeHandling _current = AoeHandling.SingleTargetUniform;

    /// <summary>当前进程的 AoE 口径（默认 SingleTargetUniform）。</summary>
    public static AoeHandling Current => _current;

    /// <summary>设定当前进程的 AoE 口径。</summary>
    public static void Set(AoeHandling mode) => _current = mode;

    /// <summary>解析命令行值：single → SingleTargetUniform，excluded → Excluded；其它值返回 false。</summary>
    public static bool TryParse(string text, out AoeHandling mode)
    {
        switch (text)
        {
            case "single":
                mode = AoeHandling.SingleTargetUniform;
                return true;
            case "excluded":
                mode = AoeHandling.Excluded;
                return true;
            default:
                mode = default;
                return false;
        }
    }
}
