using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;
using AEAssist4.JobPack.Machinist;
using AEAssist4.JobPack.Pictomancer;
using AEAssist4.JobPack.Warrior;
using AEAssist4.JobPack.WhiteMage;

namespace AEAssist4.CombatRoutine.Training;

/// <summary>运行期职业包注册入口：可执行侧在启动时调一次，重复调用按职业覆盖，安全。</summary>
public static class JobPacks
{
    /// <summary>注册本仓现有的全部生产职业包。</summary>
    public static void RegisterAll()
    {
        JobPackRegistry.Register(new BardJobPack());
        JobPackRegistry.Register(new MachinistJobPack());
        JobPackRegistry.Register(new PictomancerJobPack());
        JobPackRegistry.Register(new WhiteMageJobPack());
        JobPackRegistry.Register(new WarriorJobPack());
    }
}
