namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一条读数的证据等级，报告与诊断行必须逐字带：`exact(cast)` 来自 `cast`，`exact(buff)` 来自
/// `applybuff`/`refreshbuff`，`exact(gauge)` 来自 `gaugeupdate`（要求量谱属诗人，`data1` 最低字节 = 23），
/// `derived` 是从别的读数反推。混档报告会让读数不可比。
/// </summary>
public enum FflogsV2Evidence
{
    ExactCast,

    ExactBuff,

    ExactGauge,

    Derived,
}
