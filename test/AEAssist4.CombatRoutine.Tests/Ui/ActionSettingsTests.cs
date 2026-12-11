using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.Services;
using AEAssist4.Simulation;
using AEAssist4.Simulator.DalamudMock;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 框架级技能页面与兼容有序列表的恢复。
public sealed class ActionSettingsTests
{
    [Fact]
    public void MainMenuCanSelectTheActionsModule()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDalamudHost>(new MockDalamudHost(new SimulatedCombatWorld()));
        ServiceRegistrar.Register(services);
        using var provider = services.BuildServiceProvider();
        var modules = provider.GetRequiredService<ModuleManager>();
        foreach (var module in provider.GetServices<IModule>())
            modules.Register(module);
        modules.Initialize();

        modules.SelectModule("actions");

        Assert.Equal("module.actions", modules.SelectedModule?.Info.LocKey);
    }

    [Fact]
    public async Task RemovingAnOptionPreservesTheOtherSavedListEntries()
    {
        using var directory = new TemporaryDirectory();
        var identity = new RotationIdentity(new("demo"), new("rotation"));
        var path = Path.Combine(directory.Path, RotationUiService.ControlPanelFile);
        await using var store = new AtomicJsonStore<RotationUiService.ValueFile>(path, 1, new(identity, new()));
        var oldValue = SettingValue.FromOrderedUniqueList(["second", "removed", "first"]);
        await store.SaveAsync(new(identity, new() { ["ban"] = RotationUiService.StoredValue.From(oldValue) }), 1,
            TestContext.Current.CancellationToken);
        var control = new UiControl("ban", "ban", UiControlKind.OrderedUniqueList,
            SettingValue.FromOrderedUniqueList([]), [new("first", "first"), new("second", "second")], Capacity: 2)
        { DiscardUnknownListOptionsOnLoad = true };
        await using var session = new RotationUiService().CreateSession(identity, PackageSessionKey.Create("demo"),
            directory.Path, new RotationUi([control], [], []), new HashSet<string>());

        for (var attempt = 0; attempt < 200 && session.ContractSettings["ban"].Items!.Count == 0; attempt++)
        {
            session.PublishFrame();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        Assert.Equal(["second", "first"], session.ContractSettings["ban"].Items);
        Assert.False(session.SetControl("ban", oldValue));
    }
}
