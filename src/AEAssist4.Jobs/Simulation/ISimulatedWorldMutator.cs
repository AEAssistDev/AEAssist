namespace AEAssist4.Jobs;

/// <summary>模拟世界的受控写入面：供职业模拟钩子在动作结算后安全施加自定义效果。</summary>
public interface ISimulatedWorldMutator
{
    /// <summary>给玩家施加或刷新一条由自身拥有的状态。</summary>
    void ApplyPlayerStatus(uint statusId, long durationMs, byte stacks = 1);

    /// <summary>移除玩家身上由自身拥有的状态；<paramref name="singleStack"/> 为 true 时仅扣减 1 层。</summary>
    void RemovePlayerStatus(uint statusId, bool singleStack = false);

    /// <summary>给本次动作目标（或当前目标）施加或刷新一条由玩家拥有的状态。</summary>
    void ApplyTargetStatus(uint statusId, long durationMs, byte stacks = 1);

    /// <summary>移除本次动作目标（或当前目标）身上由玩家拥有的状态。</summary>
    void RemoveTargetStatus(uint statusId);

    /// <summary>按增量修改玩家当前 MP（正数回蓝、负数耗蓝，自动钳位在 [0, MaxMp]）。</summary>
    void ModifyMp(long delta);

    /// <summary>将指定动作所属复唱组的已过去时间往前推进 <paramref name="advanceMs"/> 毫秒（缩短剩余冷却）。</summary>
    void AdvanceActionRecastMs(uint actionId, long advanceMs);

    /// <summary>写入职业定义自管量谱槽位；越界或槽位未声明时返回 false。</summary>
    bool TryWriteCustomGaugeField(byte slot, int value);
}
