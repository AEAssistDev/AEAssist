namespace AEAssist4.Trust.EncounterSdk;

/// <summary>
/// 副本机制组件抽象基类，完整覆盖 BossModReborn 24 类事件虚方法与跨阶段生命周期控制。
/// 所有子类在 <see cref="Update"/>、<see cref="Emit"/> 与事件回调热路径须保持 0 B 堆分配。
/// </summary>
public abstract class EncounterComponent
{
    /// <summary>构造绑定至指定副本模块的机制组件。</summary>
    protected EncounterComponent(EncounterModule module)
    {
        Module = module ?? throw new ArgumentNullException(nameof(module));
    }

    /// <summary>所属副本模块。</summary>
    protected EncounterModule Module { get; }

    /// <summary>当前战斗 Pull 级跨阶段黑板快捷访问。</summary>
    protected EncounterBlackboard Blackboard => Module.Blackboard;

    /// <summary>
    /// 指示组件在阶段切换时是否继续存活。
    /// 默认为 <c>false</c>（转阶段自动卸载）；跨阶段追踪类组件（如拘束器追踪器）覆写为 <c>true</c>。
    /// </summary>
    public virtual bool KeepOnPhaseChange => false;

    /// <summary>当前组件是否处于激活状态。</summary>
    public bool IsActive { get; internal set; }

    /// <summary>组件被激活加入模块时调用。</summary>
    public virtual void OnActivated() { }

    /// <summary>组件被停用移出模块时调用。</summary>
    public virtual void OnDeactivated() { }

    /// <summary>当模块发生阶段切换且本组件 <see cref="KeepOnPhaseChange"/> 为 true 时调用。</summary>
    public virtual void OnPhaseChanged(string oldPhaseId, string newPhaseId) { }

    /// <summary>整场战斗重置时清空组件内部状态（零堆分配）。</summary>
    public virtual void Reset() { }

    // ─────────────────────────── 24 类标准战斗事件虚方法 ───────────────────────────

    /// <summary>1. 场内实体生成。</summary>
    public virtual void OnActorCreated(in EncounterActor actor, float nowSec) { }

    /// <summary>2. 场内实体销毁。</summary>
    public virtual void OnActorDestroyed(in EncounterActor actor, float nowSec) { }

    /// <summary>3. 场内实体死亡。</summary>
    public virtual void OnActorDeath(in EncounterActor actor, float nowSec) { }

    /// <summary>4. 实体变为可选中。</summary>
    public virtual void OnActorTargetable(in EncounterActor actor, float nowSec) { }

    /// <summary>5. 实体变为不可选中。</summary>
    public virtual void OnActorUntargetable(in EncounterActor actor, float nowSec) { }

    /// <summary>6. 实体渲染标志位变化。</summary>
    public virtual void OnActorRenderFlagsChanged(in EncounterActor actor, uint oldFlags, uint newFlags, float nowSec) { }

    /// <summary>7. 实体获得 Buff/Debuff 状态。</summary>
    public virtual void OnStatusGain(in EncounterActor actor, in ActorStatusEvent status, float nowSec) { }

    /// <summary>8. 实体失去 Buff/Debuff 状态。</summary>
    public virtual void OnStatusLose(in EncounterActor actor, in ActorStatusEvent status, float nowSec) { }

    /// <summary>9. 实体建立连线。</summary>
    public virtual void OnTethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec) { }

    /// <summary>10. 实体断开连线。</summary>
    public virtual void OnUntethered(in EncounterActor source, in ActorTetherEvent tether, float nowSec) { }

    /// <summary>11. 实体开始咏唱技能。</summary>
    public virtual void OnCastStarted(in EncounterActor caster, in ActorCastInfo cast, float nowSec) { }

    /// <summary>12. 实体咏唱完成或取消。</summary>
    public virtual void OnCastFinished(in EncounterActor caster, in ActorCastInfo cast, float nowSec) { }

    /// <summary>13. 技能产生战果结算（ActionEffect / EventCast）。</summary>
    public virtual void OnEventCast(in EncounterActor caster, in ActorCastInfo cast, float nowSec) { }

    /// <summary>14. 实体头顶出现点名标点（Headmarker / EventIcon）。</summary>
    public virtual void OnEventIcon(in EncounterActor actor, uint iconId, ulong targetEntityId, float nowSec) { }

    /// <summary>15. 实体触发特效（EventVfx）。</summary>
    public virtual void OnEventVfx(in EncounterActor actor, uint vfxId, ulong targetEntityId, float nowSec) { }

    /// <summary>16. 事件对象状态变化（EState）。</summary>
    public virtual void OnActorEState(in EncounterActor actor, ushort state, float nowSec) { }

    /// <summary>17. 事件对象动画变化（EAnim）。</summary>
    public virtual void OnActorEAnim(in EncounterActor actor, ushort param1, ushort param2, float nowSec) { }

    /// <summary>18. 实体播放动作时间轴（PlayActionTimeline）。</summary>
    public virtual void OnActorPlayActionTimeline(in EncounterActor actor, ushort timelineId, float nowSec) { }

    /// <summary>19. NPC 喊话台词（NpcYell）。</summary>
    public virtual void OnActorNpcYell(in EncounterActor actor, ushort yellId, float nowSec) { }

    /// <summary>20. 实体模型状态变化（ModelState）。</summary>
    public virtual void OnActorModelStateChanged(in EncounterActor actor, ushort oldState, ushort newState, float nowSec) { }

    /// <summary>21. 实体事件状态字节变化（EventState）。</summary>
    public virtual void OnActorEventStateChanged(in EncounterActor actor, byte oldState, byte newState, float nowSec) { }

    /// <summary>22. 场地机关状态变化（MapEffect）。</summary>
    public virtual void OnMapEffect(in MapEffectEvent mapEffect) { }

    /// <summary>23. 旧式场地机关包（LegacyMapEffect）。</summary>
    public virtual void OnLegacyMapEffect(byte sequence, byte param, ReadOnlySpan<byte> data, float nowSec) { }

    /// <summary>24. 副本导演状态更新（DirectorUpdate）。</summary>
    public virtual void OnDirectorUpdate(in DirectorUpdateEvent directorUpdate) { }

    // ─────────────────────────── 每帧热路径 ───────────────────────────

    /// <summary>每帧更新内部计时与状态（零堆分配）。</summary>
    public virtual void Update(in EncounterWorldView world) { }

    /// <summary>向统一机制槽提交当前帧的危险、目标、槽位与雷达标注（零堆分配）。</summary>
    public virtual void Emit(in EncounterWorldView world, ITrustMechanicSink sink) { }
}
