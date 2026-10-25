namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条读数的**证据等级**。三档不是形容词，是"这份数字从哪来"的分类，报告与诊断行必须逐字带：
///
///   * <see cref="ExactCast"/> — 直接来自 `cast` 事件（动作 id 与时刻），v1 时代就有，最强也最平常；
///   * <see cref="ExactBuff"/> — 直接来自 `applybuff` / `refreshbuff`（鹰眼 3861 → 事件里是 1003861）；
///   * <see cref="ExactGauge"/> — 直接来自 `gaugeupdate` 解码出的量谱字段（**只在诗人自己上传的报告里成立**，
///     判据是 `data1` 最低字节 = 23；量谱属于别人时这一档一律不许用）；
///   * <see cref="Derived"/> — 从别的读数反推（例如 v1 的 `repertoire:full`，或"辉煌箭发数 → 鹰眼序号"）。
///
/// 混档报告等于让读数不可比：`exact(buff)` 的脚本与 `derived` 的脚本不能放在同一列里比。
/// </summary>
public enum FflogsV2Evidence
{
    /// <summary>直接来自 `cast` 事件。</summary>
    ExactCast,

    /// <summary>直接来自 `applybuff` / `refreshbuff`。</summary>
    ExactBuff,

    /// <summary>直接来自 `gaugeupdate` 解码（要求量谱属于诗人自己）。</summary>
    ExactGauge,

    /// <summary>从别的读数反推。</summary>
    Derived,
}
