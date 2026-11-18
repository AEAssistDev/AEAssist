using System.Text.Json;
using System.Text.Json.Serialization;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>表文件的根：参数、相位表来源、条目（同参数两次落盘必须逐字节相同，因此没有时间戳）。</summary>
internal sealed class ApexTableFile
{
    /// <summary>格式标识（<see cref="ApexTable.Schema"/>）。</summary>
    public string Schema { get; set; } = ApexTable.Schema;

    /// <summary>条目规范行的 SHA-256。</summary>
    public string Hash { get; set; } = "";

    /// <summary>前缀窗口（毫秒）。</summary>
    public long PrefixMs { get; set; }

    /// <summary>整场推进余量（毫秒）。</summary>
    public int AdvanceSlackMs { get; set; }

    /// <summary>覆盖的集。</summary>
    public string[] Sets { get; set; } = [];

    /// <summary>每集的爆发窗（相位表的来源）。</summary>
    public ApexTablePhaseRow[] Phases { get; set; } = [];

    /// <summary>条目。</summary>
    public ApexTableFileRow[] Entries { get; set; } = [];
}

/// <summary>表文件里一集的相位来源：窗区间原文与是否声明。</summary>
internal sealed class ApexTablePhaseRow
{
    /// <summary>集名。</summary>
    public string Set { get; set; } = "";

    /// <summary>轴文件里声明的 Allowed 窗（<c>[start,end)</c> 用分号连接；空表示未声明）。</summary>
    public string Windows { get; set; } = "";

    /// <summary>是否声明了任何 Allowed 窗。</summary>
    public bool Declared { get; set; }
}

/// <summary>表文件里的一行（与 <see cref="ApexTableEntry"/> 一一对应，字段都是令牌形式）。</summary>
internal sealed class ApexTableFileRow
{
    /// <summary>集名。</summary>
    public string Set { get; set; } = "";

    /// <summary>施放号（按相邻 GCD 决策间隔 ≥1 秒切段）。</summary>
    public int Cast { get; set; }

    /// <summary>这一段的最后一条决策的时刻。</summary>
    public long AtMs { get; set; }

    /// <summary>完整键。</summary>
    public string Key { get; set; } = "";

    /// <summary>粗键。</summary>
    public string CoarseKey { get; set; } = "";

    /// <summary>入口候选域大小。</summary>
    public int Domain { get; set; }

    /// <summary>基线三连的前缀威力。</summary>
    public double BaselinePrefix { get; set; }

    /// <summary>最优三连的前缀威力（重放量出来的）。</summary>
    public double BestPrefix { get; set; }

    /// <summary>合法叶子数。</summary>
    public int LeafCount { get; set; }

    /// <summary>三格的实际施放时刻。</summary>
    public long[] SlotAtMs { get; set; } = [];

    /// <summary>三格。</summary>
    public ApexTableFileStep[] Steps { get; set; } = [];
}

/// <summary>表文件里的一格。</summary>
internal sealed class ApexTableFileStep
{
    /// <summary>目录动作（kebab-case 令牌）。</summary>
    public string Catalog { get; set; } = "";

    /// <summary>机制侧动作 id。</summary>
    public int ActionId { get; set; }

    /// <summary>动作种类。</summary>
    public string Kind { get; set; } = "";

    /// <summary>目标令牌（<c>self</c> / <c>enemy:0x…:n</c>）。</summary>
    public string Target { get; set; } = "";

    /// <summary>建表时的即时收益。</summary>
    public float Gain { get; set; }

    /// <summary>建表时的覆盖数。</summary>
    public int Coverage { get; set; }

    /// <summary>这一格的实际施放时刻。</summary>
    public long AtMs { get; set; }
}

/// <summary>表文件的 JSON 口径：缩进、稳定、允许命名浮点字面量（与 `analyze apex` 的报告同一套）。</summary>
internal static class ApexTableJson
{
    /// <summary>序列化选项。</summary>
    internal static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    /// <summary>kebab-case 令牌还原成目录动作；未知令牌直接抛（表文件被改过）。</summary>
    internal static BardAction ParseCatalog(string token)
    {
        foreach (var action in Enum.GetValues<BardAction>())
        {
            if (string.Equals(DeviationExperiment.ActionToken(action), token, StringComparison.Ordinal))
                return action;
        }

        throw new InvalidDataException($"table catalog token '{token}' is not a bard action.");
    }
}
