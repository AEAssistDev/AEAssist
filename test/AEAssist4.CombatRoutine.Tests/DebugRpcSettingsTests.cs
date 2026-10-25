using System.Text.Json.Nodes;
using AEAssist4.Config;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.Log;
using AEAssist4.Simulator.DalamudMock;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 调试 RPC 的设置、文案与日志级别读写相关测试。
//
// 本类碰**进程级**的 `CoreLogger`（`Initialize` 会把静态 logger 换掉），所以与另外三个类同属
// `CoreLogger Dalamud sink` collection——本工程没有 `xunit.runner.json`，xunit 默认按类并行，
// 撞上就是假红。
[Collection("CoreLogger Dalamud sink")]
public sealed class DebugRpcSettingsTests
{
    [Fact]
    public void TheSwitchDefaultsToOffAndPort27183()
    {
        var settings = new Configuration().DebugRpc;

        // 默认关着：这是一个纯调试用的端点，"开着但没人知道"比"默认不监听"更糟。
        Assert.False(settings.Enabled);
        Assert.Equal(27183, settings.Port);
    }

    [Fact]
    public void BothLanguageFilesCarryEveryDebugRpcKey()
    {
        // 这条有真实前科：面板上曾经显示过裸 key（`combat.authoring_standard`）。
        // 两份表键集不一致时，缺失的那一份会把 key 原样显示给用户——不抛异常、不打日志。
        var english = Keys("en.json");
        var chinese = Keys("zh-cn.json");

        var debugKeys = english.Where(key => key.StartsWith("config.debug_rpc", StringComparison.Ordinal)).Order().ToArray();
        Assert.Equal(6, debugKeys.Length);
        Assert.All(debugKeys, key => Assert.Contains(key, chinese));
        Assert.Equal(english.Order(), chinese.Order());
    }

    [Fact]
    public void SettingTheLevelToDebugAlsoTurnsOnVerboseLogAndViceVersa()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"aeassist4-debug-level-{Guid.NewGuid():N}");
        CoreLogger.Initialize(directory);
        try
        {
            var configuration = new Configuration();
            var controller = new DebugLogLevelController(configuration, new MockDalamudHost(new Simulation.SimulatedCombatWorld()).PluginInterface);

            // 断言"返回的是**旧**级别"而不是硬编码的起点：起点取决于编译配置（Debug 包收 Debug、
            // Release 包收 Information），把它写死会让这条测试只在一种构建下成立。
            var before = controller.Current;
            Assert.Equal(before, controller.Set("debug"));
            Assert.Equal("Debug", controller.Current);
            Assert.True(configuration.CombatRoutine.VerboseLog);

            var debug = controller.Current;
            Assert.Equal(debug, controller.Set("information"));
            Assert.Equal("Info", controller.Current);
            // 非 Debug 一律写回 false：`App.Initialize` 只有"verbose 为真就降级"这一条单向路径，
            // 不双向镜像的话下次启动会把级别悄悄改回去。
            Assert.False(configuration.CombatRoutine.VerboseLog);

            // 认不出的级别什么都不改。
            Assert.Null(controller.Set("loud"));
            Assert.Equal("Info", controller.Current);
            Assert.False(configuration.CombatRoutine.VerboseLog);
        }
        finally
        {
            CoreLogger.Shutdown();
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private static IReadOnlyList<string> Keys(string fileName)
    {
        var path = Path.Combine(RepoRoot(), "src", "AEAssist4", "Config", "loc", fileName);
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        return json.Select(pair => pair.Key).ToArray();
    }

    // 文案文件的**源路径**（与 ProductionAcceptanceTests 读 benchmark-profile.json 同一个做法）：
    // 嵌入资源的清单名受 satellite 规则影响，读源文件才是"这两份 json 里到底有什么"。
    private static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AEAssist4.sln")))
            directory = directory.Parent;

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
