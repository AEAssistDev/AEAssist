using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;
using AEAssist4.JobPack.Machinist;
using AEAssist4.JobPack.Pictomancer;
using AEAssist4.JobPack.Warrior;
using AEAssist4.JobPack.WhiteMage;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>测试进程预装生产职业包，重复调用按职业覆盖。</summary>
internal static class JobPackRegistration
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Register() => JobPacks.RegisterAll();
}

/// <summary>运行期职业包集中注册入口（供需要重置注册表的隔离测试调用）。</summary>
internal static class JobPacks
{
    /// <summary>注册全部生产职业包。</summary>
    public static void RegisterAll()
    {
        JobPackRegistry.Register(new BardJobPack());
        JobPackRegistry.Register(new MachinistJobPack());
        JobPackRegistry.Register(new PictomancerJobPack());
        JobPackRegistry.Register(new WhiteMageJobPack());
        JobPackRegistry.Register(new WarriorJobPack());
    }
}
