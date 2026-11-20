using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;
using AEAssist4.JobPack.Machinist;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>运行期职业包注册入口：可执行侧在启动时调一次，重复调用按职业覆盖，安全。</summary>
public static class JobPacks
{
    /// <summary>注册本仓现有的诗人与机工包。</summary>
    public static void RegisterAll()
    {
        JobPackRegistry.Register(new BardJobPack());
        JobPackRegistry.Register(new MachinistJobPack());
    }
}
