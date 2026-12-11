using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 统一 ACR 控制面与能力导出回归测试：验证 BardAI / MachinistAI / WarriorAI / WhiteMageAI
/// 均注册了标准化的减伤/职能命令名，命令可实际调度或正确拒绝，且 <see cref="AcrCapabilityExporter"/>
/// 能完整导出动作键、变更键、命令名、热键与量谱字段。
/// </summary>
public sealed class UnifiedAcrControlSurfaceTests
{
    private static readonly NamedCommandContext EmptyContext = new(0, default);

    [Theory]
    [InlineData("BardAI", "BardAI.dll", JobId.Bard, new[] { "mit.party.troubadour", "mit.party.natures_minne", "util.cleanse.wardens_paean", "util.anti_kb" })]
    [InlineData("MachinistAI", "MachinistAI.dll", JobId.Machinist, new[] { "mit.party.tactician", "mit.party.dismantle", "util.anti_kb" })]
    [InlineData("WarriorAI", "WarriorAI.dll", JobId.Warrior, new[] { "mit.party.reprisal", "mit.party.shake_it_off", "mit.self.rampart", "mit.self.vengeance", "mit.self.bloodwhetting", "mit.self.thrill", "mit.self.holmgang", "mit.ally.nascent_flash", "util.anti_kb" })]
    [InlineData("WhiteMageAI", "WhiteMageAI.dll", JobId.WhiteMage, new[] { "mit.party.temperance", "mit.party.liturgy", "mit.party.plenary", "mit.ally.benison", "mit.ally.aquaveil", "util.anti_kb" })]
    [InlineData("PaladinAI", "PaladinAI.dll", JobId.Paladin, new[] { "mit.party.reprisal", "mit.party.divine_veil", "mit.party.passage_of_arms", "mit.self.rampart", "mit.self.sentinel", "mit.self.sheltron", "mit.self.bulwark", "mit.self.hallowed_ground", "mit.ally.intervention", "mit.ally.cover", "util.anti_kb" })]
    [InlineData("DarkKnightAI", "DarkKnightAI.dll", JobId.DarkKnight, new[] { "mit.party.reprisal", "mit.party.dark_missionary", "mit.self.rampart", "mit.self.shadow_wall", "mit.self.dark_mind", "mit.self.oblation", "mit.self.blackest_night", "mit.self.living_dead", "mit.ally.blackest_night", "mit.ally.oblation", "util.anti_kb" })]
    [InlineData("GunbreakerAI", "GunbreakerAI.dll", JobId.Gunbreaker, new[] { "mit.party.reprisal", "mit.party.heart_of_light", "mit.self.rampart", "mit.self.nebula", "mit.self.camouflage", "mit.self.heart_of_corundum", "mit.self.aurora", "mit.self.superbolide", "mit.ally.heart_of_corundum", "mit.ally.aurora", "util.anti_kb" })]
    [InlineData("ScholarAI", "ScholarAI.dll", JobId.Scholar, new[] { "mit.party.sacred_soil", "mit.party.expedient", "mit.party.fey_illumination", "mit.party.seraph", "mit.party.seraphism", "mit.ally.excogitation", "mit.ally.protraction", "util.anti_kb" })]
    [InlineData("AstrologianAI", "AstrologianAI.dll", JobId.Astrologian, new[] { "mit.party.collective_unconscious", "mit.party.neutral_sect", "mit.party.macrocosmos", "mit.party.earthly_star", "mit.ally.exaltation", "mit.ally.celestial_intersection", "util.anti_kb" })]
    [InlineData("SageAI", "SageAI.dll", JobId.Sage, new[] { "mit.party.kerachole", "mit.party.holos", "mit.party.panhaima", "mit.party.philosophia", "mit.ally.taurochole", "mit.ally.haima", "mit.ally.krasis", "util.anti_kb" })]
    [InlineData("DancerAI", "DancerAI.dll", JobId.Dancer, new[] { "mit.party.shield_samba", "mit.party.improvisation", "mit.party.curing_waltz", "util.anti_kb" })]
    [InlineData("BlackMageAI", "BlackMageAI.dll", JobId.BlackMage, new[] { "mit.party.addle", "mit.self.manaward", "util.anti_kb" })]
    [InlineData("SummonerAI", "SummonerAI.dll", JobId.Summoner, new[] { "mit.party.addle", "mit.self.radiant_aegis", "util.anti_kb" })]
    [InlineData("RedMageAI", "RedMageAI.dll", JobId.RedMage, new[] { "mit.party.addle", "mit.party.magick_barrier", "util.anti_kb" })]
    [InlineData("BlueMageAI", "BlueMageAI.dll", JobId.BlueMage, new[] { "mit.party.addle", "mit.party.gobskin", "mit.self.diamondback", "util.cleanse.exuviation", "util.anti_kb" })]
    [InlineData("BeastmasterAI", "BeastmasterAI.dll", JobId.Beastmaster, new[] { "util.battlehorn_1", "util.battlehorn_2", "util.battlehorn_3", "mit.self.borrow" })]
    [InlineData("MonkAI", "MonkAI.dll", JobId.Monk, new[] { "mit.party.feint", "mit.party.mantra", "mit.self.riddle_of_earth", "util.true_north", "util.anti_kb" })]
    [InlineData("DragoonAI", "DragoonAI.dll", JobId.Dragoon, new[] { "mit.party.feint", "util.true_north", "util.anti_kb" })]
    [InlineData("NinjaAI", "NinjaAI.dll", JobId.Ninja, new[] { "mit.party.feint", "mit.self.shade_shift", "util.true_north", "util.anti_kb" })]
    [InlineData("SamuraiAI", "SamuraiAI.dll", JobId.Samurai, new[] { "mit.party.feint", "mit.self.tengentsu", "util.true_north", "util.anti_kb" })]
    [InlineData("ReaperAI", "ReaperAI.dll", JobId.Reaper, new[] { "mit.party.feint", "mit.self.arcane_crest", "util.true_north", "util.anti_kb" })]
    [InlineData("ViperAI", "ViperAI.dll", JobId.Viper, new[] { "mit.party.feint", "util.true_north", "util.anti_kb" })]
    public void AllFourAcrsRegisterStandardizedControlCommandsAndExportManifest(
        string folder,
        string assemblyName,
        JobId job,
        string[] expectedCommands)
    {
        var (info, rotation, frozen, manifest) = LoadPackageAndExport(folder, assemblyName, job);

        foreach (var cmd in expectedCommands)
            Assert.Contains(cmd, manifest.CommandNames);

        Assert.Contains(FrameworkBurst.Enable, manifest.MutationKeys);
        Assert.Contains(FrameworkBurst.Disable, manifest.MutationKeys);
        Assert.Equal(info.RotationId.Value, manifest.AcrId);
        Assert.NotEmpty(manifest.ActionKeys);

        // 验证命令处理器字典同样包含所有标准命令且无遗漏。
        foreach (var cmd in expectedCommands)
            Assert.True(frozen.CommandHandlers.ContainsKey(cmd), $"Missing command handler for '{cmd}' in {folder}.");
    }

    [Fact]
    public void MachinistWarriorAndWhiteMageStandardCommandsExecuteReadyActions()
    {
        // 机工：mit.party.tactician 与 util.anti_kb
        {
            var (_, _, frozen, _) = LoadPackageAndExport("MachinistAI", "MachinistAI.dll", JobId.Machinist);
            var frame = BuildFrame(JobId.Machinist, frozen.ActionCatalog);

            var tactician = frozen.CommandHandlers["mit.party.tactician"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, tactician.Outcome);
            Assert.Equal("tactician", tactician.Intent.ActionKey.Value);

            var antiKb = frozen.CommandHandlers["util.anti_kb"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, antiKb.Outcome);
            Assert.Equal("arms-length", antiKb.Intent.ActionKey.Value);
        }

        // 战士：mit.party.reprisal、mit.self.bloodwhetting、util.anti_kb、mit.ally.nascent_flash
        {
            var (_, _, frozen, _) = LoadPackageAndExport("WarriorAI", "WarriorAI.dll", JobId.Warrior);
            var frame = BuildFrame(JobId.Warrior, frozen.ActionCatalog);

            var reprisal = frozen.CommandHandlers["mit.party.reprisal"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, reprisal.Outcome);
            Assert.Equal("reprisal", reprisal.Intent.ActionKey.Value);

            var bloodwhetting = frozen.CommandHandlers["mit.self.bloodwhetting"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, bloodwhetting.Outcome);
            Assert.Equal("raw-intuition", bloodwhetting.Intent.ActionKey.Value);

            var antiKb = frozen.CommandHandlers["util.anti_kb"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, antiKb.Outcome);
            Assert.Equal("arms-length", antiKb.Intent.ActionKey.Value);

            var flash = frozen.CommandHandlers["mit.ally.nascent_flash"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, flash.Outcome);
            Assert.Equal("nascent-flash", flash.Intent.ActionKey.Value);
        }

        // 白魔：mit.party.temperance、mit.party.liturgy、mit.ally.benison、util.anti_kb
        {
            var (_, _, frozen, _) = LoadPackageAndExport("WhiteMageAI", "WhiteMageAI.dll", JobId.WhiteMage);
            var frame = BuildFrame(JobId.WhiteMage, frozen.ActionCatalog);

            var temperance = frozen.CommandHandlers["mit.party.temperance"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, temperance.Outcome);
            Assert.Equal("temperance", temperance.Intent.ActionKey.Value);

            var liturgy = frozen.CommandHandlers["mit.party.liturgy"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, liturgy.Outcome);
            Assert.Equal("liturgy-of-the-bell", liturgy.Intent.ActionKey.Value);

            var benison = frozen.CommandHandlers["mit.ally.benison"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, benison.Outcome);
            Assert.Equal("divine-benison", benison.Intent.ActionKey.Value);

            var antiKb = frozen.CommandHandlers["util.anti_kb"](frame, EmptyContext);
            Assert.Equal(NamedCommandOutcome.Execute, antiKb.Outcome);
            Assert.Equal("surecast", antiKb.Intent.ActionKey.Value);
        }
    }

    private static (RotationInfo Info, Rotation Rotation, FrozenRotation Frozen, AcrCapabilityManifest Manifest) LoadPackageAndExport(
        string folder,
        string assemblyName,
        JobId job)
    {
        var packageDir = Path.Combine(RepositoryRoots.OutputRoot(), "Output", RepositoryRoots.Configuration, "ACR", folder);
        var assemblyPath = Path.Combine(packageDir, assemblyName);
        Assert.True(File.Exists(assemblyPath), $"Built package assembly not found: {assemblyPath}");

        var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
        var packageType = assembly.GetTypes()
            .Single(t => typeof(IRoutinePackage).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        var package = (IRoutinePackage)Activator.CreateInstance(packageType)!;
        var info = Assert.Single(package.GetRotations());
        var rotation = package.CreateRotation(info.RotationId);
        var pack = JobPackRegistry.For(job);
        var manifest = AcrCapabilityExporter.FromRotation(info, rotation, pack);
        var frozen = rotation.Freeze();
        return (info, rotation, frozen, manifest);
    }

    private static CombatFrame BuildFrame(JobId job, ActionCatalog catalog)
    {
        var harness = new HeadlessCombatHarness { NowMs = 5_000 };
        harness.Player = new PlayerSnapshot(
            1, job, 100, Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000,
            IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null,
            IsDead: false, InCombat: true, CurrentTargetObjectId: 7);
        harness.Encounter = new EncounterSnapshot(true, 5_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        harness.Party.Clear();
        harness.Party.Add(new PartyMemberSnapshot(1, 1, job, 100, 100_000, 100_000, 10_000, 10_000, false)
        {
            PositionYalms = Vector3.Zero,
            IsTargetable = true,
        });
        harness.Party.Add(new PartyMemberSnapshot(2, 2, JobId.Warrior, 100, 70_000, 100_000, 10_000, 10_000, false)
        {
            Role = JobRole.Tank,
            PositionYalms = new Vector3(2, 0, 0),
            IsTargetable = true,
        });
        harness.ConfigureActions(catalog.Entries.Select(static e =>
            new ActionSamplerEntry(e.Key, e.CanonicalId, (byte)e.Kind, (byte)e.TargetCompatibility, e.RequiresReplacementResolution)).ToArray());

        CombatFrame captured = default;
        Assert.True(harness.Publish(frame => captured = frame));
        return captured;
    }


}
