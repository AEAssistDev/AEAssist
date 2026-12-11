namespace AEAssist4.CombatRoutine.Contracts;

// rotation 声明的"命名事实"：只有 ACR 自己算得出来的标量，宿主每帧取走，供时间轴条件比较。
//
// 为什么需要它：时间轴内置的事实都来自帧（动作可用性、量谱、遭遇、目标、状态），但"这首歌刷完了""自定义
// 起手走到第几步"这类判断只有 ACR 自己知道。让 ACR 注册自定义 condition 也能解决，代价是 ACR 代码跑进
// 时间轴求值器；这里换成"ACR 只报数、宿主负责比较"，求值器里仍然只有纯值。

/// <summary>命名事实的值种类。</summary>
public enum RotationFactKind : byte
{
    /// <summary>布尔。</summary>
    Bool,
    /// <summary>64 位整数。</summary>
    Int64,
    /// <summary>有限双精度浮点。</summary>
    FiniteDouble,
    /// <summary>文本字符串。</summary>
    Text
}

/// <summary>一条命名事实的声明：名字 + 值种类。</summary>
public readonly record struct RotationFactDeclaration(
    // 事实名（同一 rotation 内唯一，非空白）。
    string Name,
    // 值种类；写入的值种类必须与它一致。
    RotationFactKind Kind)
{
    /// <summary>可选事实用途说明（用于 API 文档生成）；未声明时为 null。</summary>
    public string? Summary { get; init; }
}
