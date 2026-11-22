namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 基因的种类：只列今天策略真的能吃的四档，外加"今天没有机制能表达"的第五档。
/// 参数面就是这四档各自对应的装配字段，不发明新机制。
/// </summary>
internal enum GeneCandidateKind : byte
{
    /// <summary>同一 GCD 内多发明可用时的先后偏好（`IPolicyProvider` 包装器）。</summary>
    WeaveOrder = 0,

    /// <summary>爆发窗头某一件的 `SchedulePlan.BurstHead[].GcdOffset`。</summary>
    BurstOffset = 1,

    /// <summary>绝峰箭暂缓的两个门槛（`SchedulePlan.ApexHold`）。</summary>
    ApexHold = 2,

    /// <summary>某首歌的切点提前量（`SchedulePlan.SongAxis[].CutLeadMs`）。</summary>
    SongCutLead = 3,

    /// <summary>只能靠今天不存在的机制表达：不硬塞进上面四档，单列进报告。</summary>
    NeedsMechanism = 4
}
