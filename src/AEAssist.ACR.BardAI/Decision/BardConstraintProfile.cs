namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// **三种作用各自的开关**：把角色当成可分别关掉的开关，是"约束集可被验证"的前提。
///
/// <para>
/// 关掉 <see cref="HardFilter"/> 就是在问"如果没有这条硬禁令，这台策略会不会交出不合法动作"；
/// 关掉 <see cref="HeuristicPrune"/> 就是在问"纯合法集里到底有哪些动作从来没被考虑过"；
/// 关掉 <see cref="SearchOrder"/> 就是在问"排序真的改变了选择吗，还是估值本来就分得开"。
/// </para>
/// <para>
/// <see cref="Default"/> 三档全开 = 生产行为；它必须逐位等于改造前的读数，否则"接线"与"改策略"
/// 两件事会同时发生，读数分不开。
/// </para>
/// </summary>
public readonly record struct BardConstraintProfile(bool HardFilter, bool SearchOrder, bool HeuristicPrune)
{
    /// <summary>生产默认：三档全开。</summary>
    public static BardConstraintProfile Default => new(true, true, true);

    /// <summary>三档全关：纯机制合法集，不受任何约束影响（审计与对照用）。</summary>
    public static BardConstraintProfile Off => new(false, false, false);

    /// <summary>只留合法性：关掉裁剪与排序，得到"合法但因为裁剪被移出域"之前的全集。</summary>
    public static BardConstraintProfile LegalOnly => new(true, false, false);

    /// <summary>这个角色在本档下是否生效。</summary>
    /// <param name="role">角色。</param>
    public bool Allows(BardConstraintRole role) => role switch
    {
        BardConstraintRole.HardFilter => HardFilter,
        BardConstraintRole.SearchOrder => SearchOrder,
        BardConstraintRole.HeuristicPrune => HeuristicPrune,
        _ => true,
    };

    /// <summary>
    /// 解析命令行档位：<c>all</c> / <c>none</c> / 以及 <c>hard</c>、<c>order</c>、<c>prune</c> 的任意组合
    /// （用 <c>+</c>、<c>,</c>、<c>;</c> 或空格分隔）。空串按默认处理。
    /// </summary>
    /// <param name="text">档位文本。</param>
    /// <param name="profile">解析结果；失败时是 <see cref="Default"/>。</param>
    public static bool TryParse(string? text, out BardConstraintProfile profile)
    {
        profile = Default;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var hard = false;
        var order = false;
        var prune = false;
        foreach (var token in text.Split(['+', ',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            switch (token.Trim().ToLowerInvariant())
            {
                case "all":
                    hard = true;
                    order = true;
                    prune = true;
                    break;
                case "none":
                    hard = false;
                    order = false;
                    prune = false;
                    break;
                case "hard":
                    hard = true;
                    break;
                case "order":
                    order = true;
                    break;
                case "prune":
                    prune = true;
                    break;
                default:
                    profile = Default;
                    return false;
            }
        }

        profile = new BardConstraintProfile(hard, order, prune);
        return true;
    }

    /// <summary>规范文本（写报告与控制台用）：<c>all</c> / <c>none</c> / <c>hard+order</c> 这类形式。</summary>
    public override string ToString()
    {
        if (HardFilter && SearchOrder && HeuristicPrune)
            return "all";
        if (!HardFilter && !SearchOrder && !HeuristicPrune)
            return "none";

        Span<char> buffer = stackalloc char[24];
        var written = 0;
        if (HardFilter)
            written = Append(buffer, written, "hard");
        if (SearchOrder)
            written = Append(buffer, written, "order");
        if (HeuristicPrune)
            written = Append(buffer, written, "prune");
        return new string(buffer[..written]);
    }

    private static int Append(Span<char> buffer, int written, string token)
    {
        if (written > 0 && written < buffer.Length)
            buffer[written++] = '+';
        if (written + token.Length > buffer.Length)
            return written;
        token.AsSpan().CopyTo(buffer[written..]);
        return written + token.Length;
    }
}
