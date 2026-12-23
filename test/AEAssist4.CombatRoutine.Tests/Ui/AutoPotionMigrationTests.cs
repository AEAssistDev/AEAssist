using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Services;
using AEAssist4.Simulator.Mocks;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// v1.4.0 把各 ACR 面板自带的爆发药开关并入宿主全局 AutoPotion（默认关闭），这里锁定旧存档的一次性迁移。
public sealed class AutoPotionMigrationTests
{
    private static readonly RotationIdentity ViperIdentity = new(new PackageId("AEAssist.ACR.ViperAI"), new RotationId("ai.vpr"));
    private static readonly RotationIdentity BardIdentity = new(new PackageId("AEAssist.ACR.BardAI"), new RotationId("ai.bard"));

    [Fact]
    public async Task LegacyEnabledPotionToggleEnablesGlobalAutoPotionAndIsStripped()
    {
        using var directory = new TemporaryDirectory();
        using var configDirectory = new TemporaryDirectory();
        await SeedAsync(directory.Path, ViperIdentity,
            new()
            {
                ["dummy"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
                ["potion"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
            });

        var config = new Configuration();
        var plugin = new MockPluginInterface(null!, configDirectory.Path);
        using var service = new RotationUiService(config, plugin);
        await using (var session = service.CreateSession(ViperIdentity, PackageSessionKey.Create("vpr"), directory.Path, Definition(), new HashSet<string>()))
        {
            await PublishUntilAsync(session, () => session.ContractSettings["dummy"].Bool);
            Assert.True(config.CombatRoutine.AutoPotion);
            Assert.True(config.CombatRoutine.LegacyAutoPotionMigrated);
        }

        // 旧键已从控件存档剔除，迁移后的全局开关已落盘。
        var storedText = await File.ReadAllTextAsync(Path.Combine(directory.Path, RotationUiService.ControlPanelFile), TestContext.Current.CancellationToken);
        Assert.DoesNotContain("\"potion\"", storedText);
        var saved = Assert.IsType<Configuration>(new MockPluginInterface(null!, configDirectory.Path).GetPluginConfig());
        Assert.True(saved.CombatRoutine.AutoPotion);
        Assert.True(saved.CombatRoutine.LegacyAutoPotionMigrated);

        // 用户之后主动关闭全局开关，重新加载同一存档不应被旧值重新打开。
        config.CombatRoutine.AutoPotion = false;
        await using var reloaded = service.CreateSession(ViperIdentity, PackageSessionKey.Create("vpr-reload"), directory.Path, Definition(), new HashSet<string>());
        await PublishUntilAsync(reloaded, () => reloaded.ContractSettings["dummy"].Bool);
        Assert.False(config.CombatRoutine.AutoPotion);
    }

    [Fact]
    public async Task LegacyDisabledPotionToggleLeavesGlobalAutoPotionOffAndAllowsAnotherRotationToMigrate()
    {
        using var viperDirectory = new TemporaryDirectory();
        using var warriorDirectory = new TemporaryDirectory();
        using var configDirectory = new TemporaryDirectory();
        var warriorIdentity = new RotationIdentity(new PackageId("AEAssist.ACR.WarriorAI"), new RotationId("ai.war"));
        await SeedAsync(viperDirectory.Path, ViperIdentity,
            new()
            {
                ["dummy"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
                ["potion"] = RotationUiService.StoredValue.From(SettingValue.FromBool(false)),
            });
        await SeedAsync(warriorDirectory.Path, warriorIdentity,
            new()
            {
                ["dummy"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
                ["potion"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
            });

        var config = new Configuration();
        var plugin = new MockPluginInterface(null!, configDirectory.Path);
        using var service = new RotationUiService(config, plugin);
        await using (var viper = service.CreateSession(ViperIdentity, PackageSessionKey.Create("vpr"), viperDirectory.Path, Definition(), new HashSet<string>()))
        {
            await PublishUntilAsync(viper, () => viper.ContractSettings["dummy"].Bool);
            Assert.False(config.CombatRoutine.AutoPotion);
            Assert.False(config.CombatRoutine.LegacyAutoPotionMigrated);
        }

        // 另一职业的旧开关开启时仍能完成迁移。
        await using (var warrior = service.CreateSession(warriorIdentity, PackageSessionKey.Create("war"), warriorDirectory.Path, Definition(), new HashSet<string>()))
        {
            await PublishUntilAsync(warrior, () => warrior.ContractSettings["dummy"].Bool);
            Assert.True(config.CombatRoutine.AutoPotion);
            Assert.True(config.CombatRoutine.LegacyAutoPotionMigrated);
        }

        // 用户关闭后，残余的旧存档不会再次打开全局开关。
        config.CombatRoutine.AutoPotion = false;
        await using var warriorReloaded = service.CreateSession(warriorIdentity, PackageSessionKey.Create("war-reload"), warriorDirectory.Path, Definition(), new HashSet<string>());
        await PublishUntilAsync(warriorReloaded, () => warriorReloaded.ContractSettings["dummy"].Bool);
        Assert.False(config.CombatRoutine.AutoPotion);
    }

    [Fact]
    public async Task LegacyBardEnabledPotionToggleMigrates()
    {
        using var directory = new TemporaryDirectory();
        using var configDirectory = new TemporaryDirectory();
        await SeedAsync(directory.Path, BardIdentity,
            new()
            {
                ["dummy"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
                ["auto_potion"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
            });

        var config = new Configuration();
        var plugin = new MockPluginInterface(null!, configDirectory.Path);
        using var service = new RotationUiService(config, plugin);
        await using (var session = service.CreateSession(BardIdentity, PackageSessionKey.Create("bard"), directory.Path, Definition(), new HashSet<string>()))
        {
            await PublishUntilAsync(session, () => session.ContractSettings["dummy"].Bool);
            Assert.True(config.CombatRoutine.AutoPotion);
            Assert.True(config.CombatRoutine.LegacyAutoPotionMigrated);
        }

        config.CombatRoutine.AutoPotion = false;
        await using var reloaded = service.CreateSession(BardIdentity, PackageSessionKey.Create("bard-reload"), directory.Path, Definition(), new HashSet<string>());
        await PublishUntilAsync(reloaded, () => reloaded.ContractSettings["dummy"].Bool);
        Assert.False(config.CombatRoutine.AutoPotion);
    }

    [Fact]
    public async Task LegacyBardExplicitOffPotionToggleDoesNotEnableGlobalAutoPotion()
    {
        using var directory = new TemporaryDirectory();
        using var configDirectory = new TemporaryDirectory();
        await SeedAsync(directory.Path, BardIdentity,
            new()
            {
                ["dummy"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
                ["auto_potion"] = RotationUiService.StoredValue.From(SettingValue.FromBool(false)),
            });

        var config = new Configuration();
        var plugin = new MockPluginInterface(null!, configDirectory.Path);
        using var service = new RotationUiService(config, plugin);
        await using var session = service.CreateSession(BardIdentity, PackageSessionKey.Create("bard-off"), directory.Path, Definition(), new HashSet<string>());
        await PublishUntilAsync(session, () => session.ContractSettings["dummy"].Bool);
        Assert.False(config.CombatRoutine.AutoPotion);
        Assert.False(config.CombatRoutine.LegacyAutoPotionMigrated);
    }

    [Fact]
    public async Task MigrationIsOneShotAcrossRotationsAfterUserDisablesGlobalAutoPotion()
    {
        using var viperDirectory = new TemporaryDirectory();
        using var warriorDirectory = new TemporaryDirectory();
        using var configDirectory = new TemporaryDirectory();
        var warriorIdentity = new RotationIdentity(new PackageId("AEAssist.ACR.WarriorAI"), new RotationId("ai.war"));
        await SeedAsync(viperDirectory.Path, ViperIdentity,
            new()
            {
                ["dummy"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
                ["potion"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
            });
        await SeedAsync(warriorDirectory.Path, warriorIdentity,
            new()
            {
                ["dummy"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
                ["potion"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
            });

        var config = new Configuration();
        var plugin = new MockPluginInterface(null!, configDirectory.Path);
        using var service = new RotationUiService(config, plugin);
        await using (var viper = service.CreateSession(ViperIdentity, PackageSessionKey.Create("vpr"), viperDirectory.Path, Definition(), new HashSet<string>()))
        {
            await PublishUntilAsync(viper, () => viper.ContractSettings["dummy"].Bool);
            Assert.True(config.CombatRoutine.AutoPotion);
            Assert.True(config.CombatRoutine.LegacyAutoPotionMigrated);
        }

        // 用户关闭全局开关后，其他尚未加载的职业旧存档也不能再把开关顶开。
        config.CombatRoutine.AutoPotion = false;
        await using (var warrior = service.CreateSession(warriorIdentity, PackageSessionKey.Create("war"), warriorDirectory.Path, Definition(), new HashSet<string>()))
        {
            await PublishUntilAsync(warrior, () => warrior.ContractSettings["dummy"].Bool);
            Assert.False(config.CombatRoutine.AutoPotion);
        }

        var warriorText = await File.ReadAllTextAsync(Path.Combine(warriorDirectory.Path, RotationUiService.ControlPanelFile), TestContext.Current.CancellationToken);
        Assert.DoesNotContain("\"potion\"", warriorText);
    }

    [Fact]
    public async Task PostUpdateBardSaveWithoutLegacyKeyDoesNotEnableGlobalAutoPotion()
    {
        using var directory = new TemporaryDirectory();
        using var configDirectory = new TemporaryDirectory();
        await SeedAsync(directory.Path, BardIdentity,
            new() { ["dummy"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)) });

        var config = new Configuration();
        var plugin = new MockPluginInterface(null!, configDirectory.Path);
        using var service = new RotationUiService(config, plugin);
        await using var session = service.CreateSession(BardIdentity, PackageSessionKey.Create("bard-new"), directory.Path, Definition(), new HashSet<string>());
        await PublishUntilAsync(session, () => session.ContractSettings["dummy"].Bool);
        Assert.False(config.CombatRoutine.AutoPotion);
        Assert.False(config.CombatRoutine.LegacyAutoPotionMigrated);
    }

    public static IEnumerable<object[]> BuiltInRotationLegacyPotionKeys()
    {
        yield return ["ai.pld", "potion"];
        yield return ["ai.war", "potion"];
        yield return ["ai.drk", "potion"];
        yield return ["ai.gnb", "potion"];
        yield return ["ai.whm", "potion"];
        yield return ["ai.sch", "potion"];
        yield return ["ai.ast", "potion"];
        yield return ["ai.sge", "potion"];
        yield return ["ai.mnk", "potion"];
        yield return ["ai.drg", "potion"];
        yield return ["ai.nin", "potion"];
        yield return ["ai.sam", "potion"];
        yield return ["ai.rpr", "potion"];
        yield return ["ai.vpr", "potion"];
        yield return ["ai.bard", "auto_potion"];
        yield return ["ai.mch", "potion"];
        yield return ["ai.dnc", "potion"];
        yield return ["ai.blm", "potion"];
        yield return ["ai.smn", "potion"];
        yield return ["ai.rdm", "potion"];
        yield return ["ai.pct", "potion"];
        yield return ["ai.blu", "potion"];
        yield return ["ai.bst", "potion"];
    }

    [Theory]
    [MemberData(nameof(BuiltInRotationLegacyPotionKeys))]
    public async Task EveryBuiltInActionPackageMigratesItsLegacyPotionSwitch(string rotationId, string legacyKey)
    {
        using var directory = new TemporaryDirectory();
        using var configDirectory = new TemporaryDirectory();
        var identity = new RotationIdentity(new PackageId(rotationId), new RotationId(rotationId));
        await SeedAsync(directory.Path, identity,
            new()
            {
                ["dummy"] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
                [legacyKey] = RotationUiService.StoredValue.From(SettingValue.FromBool(true)),
            });

        var config = new Configuration();
        var plugin = new MockPluginInterface(null!, configDirectory.Path);
        using var service = new RotationUiService(config, plugin);
        await using var session = service.CreateSession(identity, PackageSessionKey.Create(rotationId), directory.Path, Definition(), new HashSet<string>());
        await PublishUntilAsync(session, () => session.ContractSettings["dummy"].Bool);
        Assert.True(config.CombatRoutine.AutoPotion);
        Assert.True(config.CombatRoutine.LegacyAutoPotionMigrated);
    }

    private static RotationUi Definition() => new(
        [new UiControl("dummy", "dummy", UiControlKind.Toggle, SettingValue.FromBool(false))],
        [],
        []);

    private static async Task SeedAsync(string directory, RotationIdentity identity, Dictionary<string, RotationUiService.StoredValue> values)
    {
        var path = Path.Combine(directory, RotationUiService.ControlPanelFile);
        await using var store = new AtomicJsonStore<RotationUiService.ValueFile>(path, 1, new(identity, new()));
        await store.SaveAsync(new(identity, values), 1, TestContext.Current.CancellationToken);
    }

    private static async Task PublishUntilAsync(IRotationUiSession session, Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            session.PublishFrame();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        session.PublishFrame();
        Assert.True(condition());
    }
}
