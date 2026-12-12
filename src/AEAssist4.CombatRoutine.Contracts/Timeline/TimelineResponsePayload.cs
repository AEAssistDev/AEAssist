namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 加载方随副本轴送达的职业无关原始应对轴载荷：原始 JSON 全文、副本轴内容哈希与来源描述。
/// 宿主只负责读取文件并核对副本轴哈希，具体职业专属字段由对应职业定义自行解析。
/// </summary>
/// <param name="RawJson">应对轴原始 JSON 文本。</param>
/// <param name="ScheduleHash">应对轴声明对应的副本轴内容哈希。</param>
/// <param name="Origin">错误诊断中的来源描述（文件路径或 <c>&lt;inline&gt;</c>）。</param>
public sealed record TimelineResponsePayload(string RawJson, string ScheduleHash, string Origin = "<inline>");
