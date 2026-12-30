namespace AEAssist4.DutyFlow;

/// <summary>背包与所属军团军票的同帧快照。</summary>
public readonly record struct DutyLoopSnapshot(int FreeSlots, int Seals, int MaxSeals);

/// <summary>每次提交后必须由宿主确认的维护动作。</summary>
public enum DutyLoopAction
{
    TurnIn,
    Exchange,
    ExtractMateria,
    OpenCoffer,
    Desynthesize,
    Restock
}

/// <summary>循环战备端口。Start 仅调用一次，返回等待后只通过 Poll 验证结果。</summary>
public interface IDutyLoopPort
{
    /// <summary>依赖心跳或会自行推进的外部任务不能冻结，暂停时必须停止并人工复核。</summary>
    bool CancelOnPause => false;
    bool TryRead(out DutyLoopSnapshot snapshot);
    bool TryCount(uint itemId, out int count) { count = 0; return false; }
    bool TryReadBuffs(out bool spiritbond, out bool experience)
    {
        spiritbond = experience = false;
        return false;
    }
    DutyFlowPortResult Start(DutyLoopAction action, DutyLoopOptions options);
    DutyFlowPortResult Poll();
    void Cancel();
}
