using AEAssist4.JobPack;
using AEAssist4.JobPack.Astrologian;
using AEAssist4.JobPack.Bard;
using AEAssist4.JobPack.Beastmaster;
using AEAssist4.JobPack.BlackMage;
using AEAssist4.JobPack.BlueMage;
using AEAssist4.JobPack.Dancer;
using AEAssist4.JobPack.DarkKnight;
using AEAssist4.JobPack.Dragoon;
using AEAssist4.JobPack.Gunbreaker;
using AEAssist4.JobPack.Machinist;
using AEAssist4.JobPack.Monk;
using AEAssist4.JobPack.Ninja;
using AEAssist4.JobPack.Paladin;
using AEAssist4.JobPack.Pictomancer;
using AEAssist4.JobPack.Reaper;
using AEAssist4.JobPack.RedMage;
using AEAssist4.JobPack.Sage;
using AEAssist4.JobPack.Samurai;
using AEAssist4.JobPack.Scholar;
using AEAssist4.JobPack.Summoner;
using AEAssist4.JobPack.Viper;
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
        JobPackRegistry.Register(new PaladinJobPack());
        JobPackRegistry.Register(new DarkKnightJobPack());
        JobPackRegistry.Register(new GunbreakerJobPack());
        JobPackRegistry.Register(new ScholarJobPack());
        JobPackRegistry.Register(new AstrologianJobPack());
        JobPackRegistry.Register(new SageJobPack());
        JobPackRegistry.Register(new DancerJobPack());
        JobPackRegistry.Register(new BlackMageJobPack());
        JobPackRegistry.Register(new SummonerJobPack());
        JobPackRegistry.Register(new RedMageJobPack());
        JobPackRegistry.Register(new BlueMageJobPack());
        JobPackRegistry.Register(new BeastmasterJobPack());
        JobPackRegistry.Register(new MonkJobPack());
        JobPackRegistry.Register(new DragoonJobPack());
        JobPackRegistry.Register(new NinjaJobPack());
        JobPackRegistry.Register(new SamuraiJobPack());
        JobPackRegistry.Register(new ReaperJobPack());
        JobPackRegistry.Register(new ViperJobPack());
    }
}
