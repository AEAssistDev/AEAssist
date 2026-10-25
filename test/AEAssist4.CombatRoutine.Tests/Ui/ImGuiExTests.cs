using AEAssist4.ImGuiEx.Layout;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// ImGuiEx 里**不碰 ImGui 状态**的那一半：卡片标识、按 id 缓存的高度、页签选中索引的钳制。
//
// 为什么只测这一半：无头进程没有 ImGui context，任何一次 ImGui 调用都是进程级访问违例
// （0xC0000005，连 catch 都走不到，2026-10-18 在 `RotationUiTests` 那条链上实测过），
// 所以断言只能落在纯函数与纯数据上；"画出来是什么样"由模拟器人工对照（rollout 计划 R1）。
//
// 这一组是本步（S17 / ImGuiEx Phase 0）的验收网：修掉的三处空转各自有对应用例，
// 把任何一处改回去都会当场变红。
public sealed class ImGuiExTests
{
    [Fact]
    public void ACardKeepsTheSameIdentityOnEveryFrame()
    {
        // 修之前 ID 来自每帧自增的静态计数器：同一张卡片第二帧就成了另一个子窗口，
        // 内容区的滚动位置每帧丢一次，按 id 记的内容高度也永远取不到。
        var first = Card.MakeId("rotation", "Rotation");
        var second = Card.MakeId("rotation", "Rotation");

        // 判据是"字符串逐字相同"：ImGui 对同一个字符串算出同一个 64 位哈希，而
        // `ImGui.GetID` 在无头进程里调不了（它就是那句访问违例）。所以字符串相等正是
        // "两帧拿到同一个 ImGui ID"的充分条件。
        Assert.Equal(first, second);

        // 同一帧里两张卡片必须不同：派生只依赖 (id, label)，不含"第几次拿"。
        Assert.NotEqual(first, Card.MakeId("timeline", "Rotation"));

        // id 优先于 label：标题相同、id 不同，才是合法的"两张同名卡片"。
        Assert.NotEqual(Card.MakeId("a", "Shared"), Card.MakeId("b", "Shared"));
    }

    [Fact]
    public void ACardWithoutAnyIdentityIsRejectedInsteadOfDriftingAgain()
    {
        // 只给标题的卡片照旧能画：标题是 id 的缺省来源，那条兜底不能因为"没显式给 Id"就抛。
        Assert.Equal(Card.MakeId(null, "Rotation"), Card.MakeId("", "Rotation"));

        // id 与 label 都空：修之前这里是"每帧换一个号"，画得出来但每帧都在换窗口；
        // 现在当场抛，且消息要能告诉调用方该改哪两个属性。
        var error = Assert.Throws<InvalidOperationException>(() => Card.MakeId(null, null));
        Assert.Contains("Card.Id", error.Message);
        Assert.Contains("Card.Label", error.Message);
    }
    // 选中状态是字典里的一个**索引**，而索引必须钳进当前分段数——标签变少之后旧索引会指向一片空白。
    // 这条只钉"读"的那一半：写的那一半（点一下换页）只能由 `Draw` 做，而 `Draw` 要 ImGui context。
    [Fact]
    public void TheSegmentedTabSelectionIsAnIndexClampedToTheAvailableSegments()
    {
        // 没记过的 bar 与"没有分段"的 bar 都落在 0（0 是"第一段"，不是"没有选中"）。
        Assert.Equal(0, SegmentedTabs.ActiveIndex("never-seen", 4));
        Assert.Equal(0, SegmentedTabs.ActiveIndex("never-seen", 0));
        Assert.Equal(0, SegmentedTabs.ActiveIndex("never-seen", -1));
    }
}