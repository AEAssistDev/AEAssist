using AEAssist4.CombatRoutine.Ui;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Windows;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 浮层上的项被画成哪一类：**三分判据是纯函数**，因为它在界面上出错时不报错。
//
// 三种错法各自的形态：值类控件被画成按钮 = "点了没反应"；动作被静默吞掉 = "我声明了但浮层上没有"；
// 开关的正负状态画反 = "我关了它却还在打"。三种都没有异常、没有日志，声明面测试也全绿，
// 所以判据必须离开 ImGui 才能被钉住。
public sealed class OverlayItemKindTests
{
    // 八个 kind 逐个写出来（`UiControlKind` 今天有八个成员）。**这一条故意不复用 Theory 的数据源**：
    // 用例里逐项写死的期望值就是"三分判据"本身，少一个 kind 时这里会少一行、枚举加成员时这里会红。
    [Fact]
    public void TheEightControlKindsMapExplicitly()
    {
        Assert.Equal(OverlayItemRenderKind.Toggle, OverlayItemKind.Classify(UiControlKind.Toggle));
        Assert.Equal(OverlayItemRenderKind.Action, OverlayItemKind.Classify(UiControlKind.Button));
        Assert.Equal(OverlayItemRenderKind.Omitted, OverlayItemKind.Classify(UiControlKind.Select));
        Assert.Equal(OverlayItemRenderKind.Omitted, OverlayItemKind.Classify(UiControlKind.Slider));
        Assert.Equal(OverlayItemRenderKind.Omitted, OverlayItemKind.Classify(UiControlKind.Text));
        Assert.Equal(OverlayItemRenderKind.Omitted, OverlayItemKind.Classify(UiControlKind.Integer));
        Assert.Equal(OverlayItemRenderKind.Omitted, OverlayItemKind.Classify(UiControlKind.OrderedUniqueList));
        Assert.Equal(OverlayItemRenderKind.Omitted, OverlayItemKind.Classify(UiControlKind.StructuredList));
    }

    // 判据**没有兜底**：一个没分类的 kind 必须当场抛，而不是被静默算成 `Omitted`。
    // 兜底那一行的症状是"将来加了一个新控件类型，浮层上永远没有它，而没有任何东西说为什么"。
    // 用 200 这个值而不是"未来的某个成员"：它现在就必须走这条兜不住的路。
    [Fact]
    public void AnUndefinedKindIsNotSilentlyOmitted()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => OverlayItemKind.Classify((UiControlKind)200));
    }

    // 网格只数"画得出来"的项：一个窗格里列了两个滑块 = 0 项（连占位都不该有）。
    //
    // 走的不是"再算一遍"，而是渲染器自己那张项表（`RotationOverlayRenderer.BuildItems`）——
    // 它同时是"值类控件静默不画"那条判据的落点。混进一个开关时只算 1 项，反向钉住
    // "不是把所有项都判成 Omitted 也能绿"。
    [Fact]
    public void OmittedItemsAreNotCountedInTheGrid()
    {
        var pane = new OverlayPane("controls", string.Empty, OverlayPaneKind.Controls, ["volume", "delay"]);
        UiControl[] controls =
        [
            new("volume", "volume", UiControlKind.Slider, SettingValue.FromFiniteDouble(0.5)),
            new("delay", "delay", UiControlKind.Slider, SettingValue.FromFiniteDouble(0.5))
        ];

        var omitted = RotationOverlayRenderer.BuildItems(pane, controls, []);
        Assert.Equal(2, omitted.Count);
        Assert.All(omitted.Values, item => Assert.Equal(OverlayItemRenderKind.Omitted, item.RenderKind));
        Assert.Equal(0, RenderableCount(omitted));

        // 一个开关混进来：只算 1 项（窗格列的就是这两项）。
        var mixedPane = new OverlayPane("controls", string.Empty, OverlayPaneKind.Controls, ["volume", "enabled"]);
        UiControl[] mixed =
        [
            new("volume", "volume", UiControlKind.Slider, SettingValue.FromFiniteDouble(0.5)),
            new("enabled", "enabled", UiControlKind.Toggle, SettingValue.FromBool(true))
        ];
        var withToggle = RotationOverlayRenderer.BuildItems(mixedPane, mixed, []);
        Assert.Equal(1, RenderableCount(withToggle));
    }

    // 热键窗里的项一律是"按一下派发一次"，与 `Button` 控件同一类——渲染器据此画热键按钮。
    // 声明里查不到的热键（作者删了声明但布局存档里还留着）不可画，且**不是** `Omitted`：
    // 它不是"值类控件不进浮层"，而是"这一项已经不存在"，两者在网格里都不占格，但原因不同。
    [Fact]
    public void HotkeyPaneItemsAreActions()
    {
        var pane = new OverlayPane("hotkeys", string.Empty, OverlayPaneKind.Hotkeys, ["fire"]);
        RotationHotkey[] hotkeys =
        [
            new("fire", "fire", new(VirtualKeys.VK_J, Control: true), new(BindingKind.Command, "fire"))
            {
                // 复杂热键的图标声明必须进项表：漏了它的症状是"热键永远只有文本、作者却以为配了图标"。
                IconFile = "Spells/Potion.png",
            }
        ];

        var items = RotationOverlayRenderer.BuildItems(pane, [], hotkeys);
        var item = Assert.Single(items).Value;
        Assert.Equal(OverlayItemRenderKind.Action, item.RenderKind);
        Assert.True(item.IsHotkey);
        Assert.True(item.Renderable);
        Assert.Equal("Spells/Potion.png", item.IconFile);
        // binding 留着给图标解析用：`PriorityRequest` 要从它反查动作 id。
        Assert.Equal(new Binding(BindingKind.Command, "fire"), item.Binding);
    }

    // "普通热键用技能图标"的判据：`PriorityRequest` 的 SourceKey → 模板 → 动作键 → 目录里的规范 id。
    // 这条与渲染无关（不碰 ImGui），所以能直接钉；三种落空都必须给 0，而不是猜一个动作。
    [Fact]
    public void APriorityRequestHotkeyResolvesToItsActionsCanonicalId()
    {
        var definition = DefinitionWithTemplate("src.iron-jaws", "iron-jaws");
        var catalog = new ActionCatalog(
        [
            new ActionCatalogEntry(new("iron-jaws"), ActionKind.Gcd, 3560, ActionTargetCompatibility.Hostile, false),
        ]);

        Assert.Equal(3560u, RotationOverlayRenderer.CanonicalIdFor(definition, catalog, new Binding(BindingKind.PriorityRequest, "src.iron-jaws")));
        // 别的档没有"动作"可推：Command/Mutation/Preset 一律 0（调用方据此退回文本）。
        Assert.Equal(0u, RotationOverlayRenderer.CanonicalIdFor(definition, catalog, new Binding(BindingKind.Command, "src.iron-jaws")));
        // 模板查不到、以及模板指向的动作不在目录里，都是 0。
        Assert.Equal(0u, RotationOverlayRenderer.CanonicalIdFor(definition, catalog, new Binding(BindingKind.PriorityRequest, "src.missing")));
        var withoutEntry = DefinitionWithTemplate("src.iron-jaws", "not-in-catalog");
        Assert.Equal(0u, RotationOverlayRenderer.CanonicalIdFor(withoutEntry, catalog, new Binding(BindingKind.PriorityRequest, "src.iron-jaws")));
    }

    private static RotationUi DefinitionWithTemplate(string sourceKey, string actionKey)
        => new([], [], [], PriorityRequests:
        [
            new PriorityRequestTemplate(
                sourceKey,
                new ActionCatalogKey(actionKey),
                ActionLane.Gcd,
                PriorityClass.Forced,
                100,
                ActionTarget.Self,
                WeaveTiming.Asap,
                3_000,
                null,
                null,
                PriorityInterruptionPolicy.PreservePlan),
        ]);

    private static int RenderableCount(IReadOnlyDictionary<string, RotationOverlayRenderer.OverlayItem> items)
    {
        var count = 0;
        foreach (var item in items.Values)
            if (item.Renderable)
                count++;
        return count;
    }
}
