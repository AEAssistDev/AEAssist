namespace AEAssist4.Framework.Automation;

// 辅助职业表行号与该职业可独立配置的技能。
internal sealed record PhantomJob(uint RowId, PhantomAction[] Actions);
