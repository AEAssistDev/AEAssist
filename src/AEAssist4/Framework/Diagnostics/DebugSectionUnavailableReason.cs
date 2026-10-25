namespace AEAssist4.Framework.Diagnostics;

// 一个 section 不可用的原因。
//
// 这两个词与 Modules/CombatRoutine/Ui/RotationUiService.cs 的
// `CombatDiagnosticsUnavailableReason` 逐字一致——"逐 provider 隔离故障"这个形状与它的
// 出词是仓库里已有的、有测试的，照抄而不另发明一套（理由见设计文档「复核后补定的实现决定」第 5、6 条）。
internal enum DebugSectionUnavailableReason : byte
{
    // 这个 section 当前没有内容：provider 返回了 false。
    NotPublished,
    // provider 抛了异常，这一段投影被降级。
    ProviderFault
}
