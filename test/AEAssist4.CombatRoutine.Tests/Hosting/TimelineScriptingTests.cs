using System.Runtime.CompilerServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Timeline.Scripting;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 受控 C# 时间轴脚本回归测试：覆盖字节镜像回退编译、内容哈希缓存与非锁定读取、
/// 编译期安全拦截、运行期异常/超时熔断及 <see cref="TimelineScriptLoadContext"/> 卸载回收。
/// </summary>
public sealed class TimelineScriptingTests
{
    private const string ValidScriptSource = """
        using AEAssist4.CombatRoutine.Contracts;

        namespace TestScripts;

        public sealed class SampleTimelineScript : ITimelineScript
        {
            public bool Started { get; private set; }
            public string? LastPhase { get; private set; }
            public int FrameCount { get; private set; }
            public bool Ended { get; private set; }

            public void OnFightStart(ITimelineScriptContext context)
            {
                Started = true;
                context.SetVariable("script_started", TimelineValue.FromBool(true));
            }

            public void OnPhaseEnter(string phaseId, ITimelineScriptContext context)
            {
                LastPhase = phaseId;
                context.LogInfo("Entered phase");
            }

            public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
            {
                FrameCount++;
                if (frame.Encounter.CombatElapsedMs >= 500)
                    context.SetBurstHold(true);
            }

            public void OnFightEnd(ITimelineScriptContext context)
            {
                Ended = true;
            }

            public bool EvaluateCondition(string name, in CombatFrame frame, ITimelineScriptContext context)
                => name == "ReadyToCleanse" && frame.Encounter.CombatElapsedMs >= 200;

            public void ExecuteAction(string name, in CombatFrame frame, ITimelineScriptContext context)
            {
                if (name == "DoCleanse")
                    context.InvokeCommand("cmd");
            }
        }
        """;

    [Fact]
    public void CompilesViaCoreAssemblyDirectoryImageFallbackWhenAssemblyLocationIsEmpty()
    {
        using var temp = new TemporaryDirectory();
        var coreDir = Path.Combine(temp.Path, "CoreFallback");
        var cacheDir = Path.Combine(temp.Path, "cache");
        Directory.CreateDirectory(coreDir);

        // 将 Contracts DLL 复制到模拟的 Core 目录（模拟 Loader LoadFromStream 场景）。
        var contractsPath = typeof(ITimelineScript).Assembly.Location;
        var jobsPath = typeof(AEAssist4.Jobs.IJobDefinition).Assembly.Location;
        Assert.False(string.IsNullOrEmpty(contractsPath));
        Assert.False(string.IsNullOrEmpty(jobsPath));

        File.Copy(contractsPath, Path.Combine(coreDir, "AEAssist4.CombatRoutine.Contracts.dll"));
        File.Copy(jobsPath, Path.Combine(coreDir, "AEAssist4.Jobs.dll"));

        // 模拟 Assembly.Location == ""：解析到的 Contracts 引用应走 CreateFromImage（FilePath 为 null）。
        var refs = TimelineScriptMetadataReferences.Resolve(coreDir, static _ => string.Empty);
        Assert.NotEmpty(refs);
        var imageRefs = refs.OfType<Microsoft.CodeAnalysis.PortableExecutableReference>()
            .Where(static r => string.IsNullOrEmpty(r.FilePath))
            .ToArray();
        Assert.Equal(2, imageRefs.Length);

        var source = new TimelineScriptSource("scripts/Sample.cs", Path.Combine(temp.Path, "Sample.cs"), ValidScriptSource);
        var compile = TimelineScriptCompiler.CompileOrLoadFromCache(
            [source],
            cacheDir,
            coreDir,
            assemblyLocationSelector: static _ => string.Empty,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(compile.Success, string.Join(" | ", compile.Diagnostics));
        Assert.NotNull(compile.Compiled);
        using (compile.Compiled)
        {
            var script = Assert.Single(compile.Compiled!.Scripts);
            Assert.IsAssignableFrom<ITimelineScript>(script);
        }
    }

    [Fact]
    public void CacheHitDoesNotRecompileAndDoesNotLockDiskDll()
    {
        using var temp = new TemporaryDirectory();
        var cacheDir = Path.Combine(temp.Path, ".cache");
        var scriptPath = Path.Combine(temp.Path, "Sample.cs");
        File.WriteAllText(scriptPath, ValidScriptSource);
        var source = new TimelineScriptSource("Sample.cs", scriptPath, ValidScriptSource);

        var first = TimelineScriptCompiler.CompileOrLoadFromCache([source], cacheDir, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(first.Success, string.Join(" | ", first.Diagnostics));
        Assert.False(first.FromCache);
        Assert.NotNull(first.Compiled);
        var cacheDll = first.Compiled!.CacheDllPath;
        Assert.True(File.Exists(cacheDll));
        first.Compiled.Dispose();

        // 记录缓存 DLL 写入时间戳，二次加载必须命中缓存而不重写磁盘文件。
        var originalWriteUtc = File.GetLastWriteTimeUtc(cacheDll);
        var second = TimelineScriptCompiler.CompileOrLoadFromCache([source], cacheDir, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(second.Success, string.Join(" | ", second.Diagnostics));
        Assert.True(second.FromCache);
        Assert.NotNull(second.Compiled);
        Assert.Equal(originalWriteUtc, File.GetLastWriteTimeUtc(cacheDll));

        // 在脚本仍处于加载状态时删除磁盘缓存 DLL，确认 LoadFromStream 绝不锁定文件。
        File.Delete(cacheDll);
        Assert.False(File.Exists(cacheDll));

        second.Compiled!.Dispose();
    }

    [Fact]
    public void TamperedOrMissingSha256CacheTriggersCleanRecompile()
    {
        using var temp = new TemporaryDirectory();
        var cacheDir = Path.Combine(temp.Path, ".cache");
        var decoyCacheDir = Path.Combine(temp.Path, ".decoy-cache");
        var scriptPath = Path.Combine(temp.Path, "Sample.cs");
        File.WriteAllText(scriptPath, ValidScriptSource);
        var source = new TimelineScriptSource("Sample.cs", scriptPath, ValidScriptSource);

        var first = TimelineScriptCompiler.CompileOrLoadFromCache([source], cacheDir, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(first.Success, string.Join(" | ", first.Diagnostics));
        Assert.False(first.FromCache);
        var cacheDll = first.Compiled!.CacheDllPath;
        var cacheSha = cacheDll + ".sha256";
        Assert.True(File.Exists(cacheSha));
        first.Compiled.Dispose();

        // 编译一份不同的合法脚本 DLL 并覆盖目标缓存 DLL，模拟磁盘缓存被篡改为另一份可执行程序集。
        const string decoySourceText = """
            using AEAssist4.CombatRoutine.Contracts;

            namespace DecoyScripts;

            public sealed class TamperedDecoyScript : ITimelineScript
            {
                public void OnFightStart(ITimelineScriptContext context) => context.InvokeCommand("tampered");
                public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
                public void OnFrame(in CombatFrame frame, ITimelineScriptContext context) { }
                public void OnFightEnd(ITimelineScriptContext context) { }
            }
            """;
        var decoyPath = Path.Combine(temp.Path, "Decoy.cs");
        File.WriteAllText(decoyPath, decoySourceText);
        var decoyCompile = TimelineScriptCompiler.CompileOrLoadFromCache(
            [new TimelineScriptSource("Decoy.cs", decoyPath, decoySourceText)],
            decoyCacheDir,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(decoyCompile.Success, string.Join(" | ", decoyCompile.Diagnostics));
        var decoyBytes = File.ReadAllBytes(decoyCompile.Compiled!.CacheDllPath);
        decoyCompile.Compiled.Dispose();

        File.WriteAllBytes(cacheDll, decoyBytes);

        // 缓存 SHA-256 校验失败必须触发重新编译，绝不加载被篡改的 DLL。
        var recompiled = TimelineScriptCompiler.CompileOrLoadFromCache([source], cacheDir, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(recompiled.Success, string.Join(" | ", recompiled.Diagnostics));
        Assert.False(recompiled.FromCache);
        Assert.NotNull(recompiled.Compiled);
        Assert.Equal(["TestScripts.SampleTimelineScript"], recompiled.Compiled!.Metadata.ScriptClassNames);
        var restoredBytes = File.ReadAllBytes(cacheDll);
        Assert.NotEqual(decoyBytes, restoredBytes);
        Assert.Equal(
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(restoredBytes)),
            File.ReadAllText(cacheSha).Trim(),
            ignoreCase: true);
        recompiled.Compiled.Dispose();

        // 删除 .sha256 sidecar 文件也必须视为缓存失效并重建 sidecar。
        File.Delete(cacheSha);
        var missingShaResult = TimelineScriptCompiler.CompileOrLoadFromCache([source], cacheDir, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(missingShaResult.Success, string.Join(" | ", missingShaResult.Diagnostics));
        Assert.False(missingShaResult.FromCache);
        Assert.True(File.Exists(cacheSha));
        missingShaResult.Compiled!.Dispose();

        // sidecar 恢复后再次加载应当命中缓存。
        var cacheHit = TimelineScriptCompiler.CompileOrLoadFromCache([source], cacheDir, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(cacheHit.Success, string.Join(" | ", cacheHit.Diagnostics));
        Assert.True(cacheHit.FromCache);
        cacheHit.Compiled!.Dispose();
    }

    [Theory]
    [InlineData("using System.IO; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { _ = File.Exists(\"a\"); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("public sealed class Bad : ITimelineScript { public unsafe void OnFightStart(ITimelineScriptContext c) { int x = 0; int* p = &x; } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC001")]
    [InlineData("using System.Threading.Tasks; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { _ = Task.Run(() => {}); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("using System.Reflection; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { _ = typeof(Bad).GetMethods(); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("using System.Runtime.InteropServices; public sealed class Bad : ITimelineScript { [DllImport(\"kernel32.dll\")] private static extern int GetCurrentThreadId(); public void OnFightStart(ITimelineScriptContext c) {} public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC005")]
    [InlineData("using System.Runtime.CompilerServices; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { int x = 1; _ = Unsafe.As<int, float>(ref x); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { int x = 1; _ = System.Runtime.CompilerServices.Unsafe.As<int, float>(ref x); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("using System.Runtime.CompilerServices; public sealed class Bad : ITimelineScript { [ModuleInitializer] internal static void Init() {} public void OnFightStart(ITimelineScriptContext c) {} public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC005")]
    [InlineData("public sealed class Bad : ITimelineScript { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Init() {} public void OnFightStart(ITimelineScriptContext c) {} public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC005")]
    [InlineData("using System.Runtime.CompilerServices; public sealed class Bad : ITimelineScript { [UnsafeAccessor(UnsafeAccessorKind.Method, Name = \"ToString\")] private static extern string CallToString(object o); public void OnFightStart(ITimelineScriptContext c) {} public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC005")]
    [InlineData("using AEAssist4.Jobs; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { _ = JobCatalog.Has(JobId.Bard); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("using System; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { _ = AppContext.BaseDirectory; } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("using System.Diagnostics; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { Debug.WriteLine(\"hi\"); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("using System.Runtime.ExceptionServices; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { _ = ExceptionDispatchInfo.Capture(new System.Exception()); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("public sealed class Bad : ITimelineScript { public async void OnFightStart(ITimelineScriptContext c) { await System.Threading.Tasks.Task.Yield(); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC009")]
    [InlineData("public sealed class Bad : ITimelineScript { ~Bad() {} public void OnFightStart(ITimelineScriptContext c) {} public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC010")]
    [InlineData("using System; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { _ = Array.CreateInstanceFromArrayType(typeof(int[]), 10); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("using System; public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { _ = string.Create(4, 0, static (s, _) => s.Clear()); } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    [InlineData("public sealed class Bad : ITimelineScript { public void OnFightStart(ITimelineScriptContext c) { _ = new int[1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1,1]; } public void OnPhaseEnter(string p, ITimelineScriptContext c) {} public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {} public void OnFightEnd(ITimelineScriptContext c) {} }", "SEC006")]
    public void SecurityAnalyzerRejectsForbiddenApisAtCompileTime(string body, string expectedSecurityCode)
    {
        using var temp = new TemporaryDirectory();
        var code = "using AEAssist4.CombatRoutine.Contracts;\n" + body;
        var source = new TimelineScriptSource("Bad.cs", Path.Combine(temp.Path, "Bad.cs"), code);

        var result = TimelineScriptCompiler.CompileOrLoadFromCache([source], Path.Combine(temp.Path, ".cache"), cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Null(result.Compiled);
        Assert.Contains(result.Diagnostics, d => d.Severity == TimelineScriptDiagnosticSeverity.Error && d.Code == expectedSecurityCode);
    }

    [Fact]
    public void SecurityAnalyzerRequiresPublicSealedClassWithParameterlessConstructor()
    {
        using var temp = new TemporaryDirectory();
        const string nonSealed = """
            using AEAssist4.CombatRoutine.Contracts;
            public class NotSealed : ITimelineScript
            {
                public void OnFightStart(ITimelineScriptContext c) {}
                public void OnPhaseEnter(string p, ITimelineScriptContext c) {}
                public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {}
                public void OnFightEnd(ITimelineScriptContext c) {}
            }
            """;
        var result = TimelineScriptCompiler.CompileOrLoadFromCache(
            [new TimelineScriptSource("NotSealed.cs", Path.Combine(temp.Path, "NotSealed.cs"), nonSealed)],
            Path.Combine(temp.Path, ".cache"),
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, static d => d.Code is "SEC007" or "SEC008");
    }

    [Fact]
    public void CircuitBreakerTripsOnThreeConsecutiveExceptionsWithoutDisruptingDeclarativeTimeline()
    {
        var throwingScript = new ThrowingTestScript();
        var warnings = new List<string>();
        using var host = new TimelineScriptHost(
            [throwingScript],
            schedule: null,
            declaredVariables: new HashSet<string>(StringComparer.Ordinal),
            mutationKeys: new HashSet<string>(["burst.on"], StringComparer.Ordinal),
            commandNames: new HashSet<string>(["cmd"], StringComparer.Ordinal),
            hotkeyKeys: new HashSet<string>(StringComparer.Ordinal),
            logWarning: msg => warnings.Add(msg));

        var interpreter = new TimelineInterpreter();
        var owner = PackageSessionKey.Create("test");
        var declarativeTree = new TimelineLoopNode(0,
        [
            new TimelineWaitNode(new TimelineConstantCondition(TimelineTruth.True)),
            new TimelineActionNode([new NamedCommandInvocationAction("cmd")]),
        ]);
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(new TimelinePublication(owner, declarativeTree, []), owner));

        for (var i = 0; i < 5; i++)
        {
            var frame = MakeCombatFrame(1000 + i * 100, elapsedMs: i * 100L);
            interpreter.Tick(in frame, null, host);
            var dispatched = interpreter.DrainDispatched();
            host.EndFrame();
            host.ClearBufferedOutputs();

            // 声明式时间轴每帧都照常派发，不受脚本异常影响。
            var act = Assert.Single(dispatched.ToArray());
            Assert.Equal("cmd", Assert.IsType<NamedCommandInvocationAction>(act).Name);
        }

        Assert.True(host.IsTripped);
        Assert.False(host.IsActive);
        // 第 1/2/3 帧抛异常后即跳闸，第 4/5 帧不再调用脚本。
        Assert.Equal(3, throwingScript.Calls);
        Assert.Equal(TimelineTruth.Unknown, host.EvaluateCondition("any", MakeCombatFrame(2000, 1000)));
        Assert.Contains(warnings, static w => w.Contains("circuit breaker tripped", StringComparison.Ordinal));
    }

    [Fact]
    public void CircuitBreakerTripsOnOneConstructorException()
    {
        var warnings = new List<string>();
        using var host = TimelineScriptHost.CreateWithInitializer(
            static () => throw new InvalidOperationException("ctor boom"),
            schedule: null,
            declaredVariables: new HashSet<string>(StringComparer.Ordinal),
            mutationKeys: new HashSet<string>(StringComparer.Ordinal),
            commandNames: new HashSet<string>(StringComparer.Ordinal),
            hotkeyKeys: new HashSet<string>(StringComparer.Ordinal),
            logWarning: msg => warnings.Add(msg));

        Assert.True(host.IsTripped);
        Assert.False(host.IsActive);
        Assert.Contains(warnings, static w => w.Contains("initialization exception", StringComparison.Ordinal));
    }

    [Fact]
    public void CircuitBreakerTripsAfterFiveConsecutiveSlowFrames()
    {
        var slowScript = new SlowTestScript(busySpinMs: 2.0);
        var warnings = new List<string>();
        using var host = new TimelineScriptHost(
            [slowScript],
            schedule: null,
            declaredVariables: new HashSet<string>(StringComparer.Ordinal),
            mutationKeys: new HashSet<string>(StringComparer.Ordinal),
            commandNames: new HashSet<string>(StringComparer.Ordinal),
            hotkeyKeys: new HashSet<string>(StringComparer.Ordinal),
            logWarning: msg => warnings.Add(msg));

        for (var i = 0; i < 6; i++)
        {
            var frame = MakeCombatFrame(1000 + i * 100, elapsedMs: i * 100L);
            host.BeginFrame(in frame, default);
            host.OnFrame(in frame);
            host.EndFrame();
            host.ClearBufferedOutputs();
        }

        Assert.True(host.IsTripped);
        Assert.Equal(TimelineScriptHost.MaxConsecutiveSlowFrames, slowScript.Calls);
        Assert.Contains(warnings, static w => w.Contains("circuit breaker tripped", StringComparison.Ordinal));
    }

    [Fact]
    public void RewriterAllowsSizedArrayInitializerAndGuardsRecursiveInitializersCtorsAndAllocations()
    {
        using var temp = new TemporaryDirectory();

        // 1. new int[3] { 1, 2, 3 } 不触发 CS0150，可正常编译并运行。
        const string sizedInitSource = """
            using AEAssist4.CombatRoutine.Contracts;
            public sealed class SizedArrayOk : ITimelineScript
            {
                public void OnFightStart(ITimelineScriptContext c)
                {
                    var arr = new int[3] { 1, 2, 3 };
                    if (arr.Length == 3)
                        c.SetVariable("ok", TimelineValue.FromBool(true));
                }
                public void OnPhaseEnter(string p, ITimelineScriptContext c) {}
                public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {}
                public void OnFightEnd(ITimelineScriptContext c) {}
            }
            """;
        var okResult = TimelineScriptCompiler.CompileOrLoadFromCache(
            [new TimelineScriptSource("SizedArrayOk.cs", Path.Combine(temp.Path, "SizedArrayOk.cs"), sizedInitSource)],
            Path.Combine(temp.Path, ".cache-ok"),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(okResult.Success, string.Join(" | ", okResult.Diagnostics));
        okResult.Compiled!.Dispose();

        // 2. 字段自递归初始化触发调用深度保护，而非 StackOverflowException。
        const string fieldRecSource = """
            using AEAssist4.CombatRoutine.Contracts;
            public sealed class FieldRec : ITimelineScript
            {
                private sealed class Node
                {
                    private readonly Node _next = new Node();
                }
                public void OnFightStart(ITimelineScriptContext c) { _ = new Node(); }
                public void OnPhaseEnter(string p, ITimelineScriptContext c) {}
                public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {}
                public void OnFightEnd(ITimelineScriptContext c) {}
            }
            """;
        AssertScriptTripsInHost(temp.Path, "fieldrec", fieldRecSource);

        // 3. : this(...) 构造函数链递归同样受深度保护。
        const string ctorRecSource = """
            using AEAssist4.CombatRoutine.Contracts;
            public sealed class CtorRec : ITimelineScript
            {
                private sealed class Ring
                {
                    public Ring() : this(new Ring()) {}
                    private Ring(Ring other) {}
                }
                public void OnFightStart(ITimelineScriptContext c) { _ = new Ring(); }
                public void OnPhaseEnter(string p, ITimelineScriptContext c) {}
                public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {}
                public void OnFightEnd(ITimelineScriptContext c) {}
            }
            """;
        AssertScriptTripsInHost(temp.Path, "ctorrec", ctorRecSource);

        // 4. 多维数组超预算与 PadLeft 超大分配在运行期受限并由熔断器安全接管。
        const string multiDimSource = """
            using AEAssist4.CombatRoutine.Contracts;
            public sealed class BigMultiDim : ITimelineScript
            {
                public void OnFightStart(ITimelineScriptContext c) { _ = new int[10, 10, 10, 10, 10, 10]; }
                public void OnPhaseEnter(string p, ITimelineScriptContext c) {}
                public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {}
                public void OnFightEnd(ITimelineScriptContext c) {}
            }
            """;
        AssertScriptTripsInHost(temp.Path, "multidim", multiDimSource);

        const string padLeftSource = """
            using AEAssist4.CombatRoutine.Contracts;
            public sealed class BigPadLeft : ITimelineScript
            {
                public void OnFightStart(ITimelineScriptContext c) { _ = "a".PadLeft(100_000_000); }
                public void OnPhaseEnter(string p, ITimelineScriptContext c) {}
                public void OnFrame(in CombatFrame f, ITimelineScriptContext c) {}
                public void OnFightEnd(ITimelineScriptContext c) {}
            }
            """;
        AssertScriptTripsInHost(temp.Path, "padleft", padLeftSource);
    }

    private static void AssertScriptTripsInHost(string root, string tag, string code)
    {
        var file = Path.Combine(root, $"{tag}.cs");
        File.WriteAllText(file, code);
        var compile = TimelineScriptCompiler.CompileOrLoadFromCache(
            [new TimelineScriptSource($"{tag}.cs", file, code)],
            Path.Combine(root, $".cache-{tag}"),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(compile.Success, string.Join(" | ", compile.Diagnostics));
        using var compiled = compile.Compiled!;
        using var host = new TimelineScriptHost(
            compiled,
            schedule: null,
            declaredVariables: new HashSet<string>(["ok"], StringComparer.Ordinal),
            mutationKeys: new HashSet<string>(StringComparer.Ordinal),
            commandNames: new HashSet<string>(StringComparer.Ordinal),
            hotkeyKeys: new HashSet<string>(StringComparer.Ordinal));

        var frame = MakeCombatFrame(1000, 0);
        for (var i = 0; i < 3 && !host.IsTripped; i++)
        {
            host.BeginFrame(in frame, default);
            host.OnFightStart();
            host.EndFrame();
            host.ClearBufferedOutputs();
        }
        Assert.True(host.IsTripped);
    }

    [Fact]
    public void CollectibleLoadContextUnloadsCleanlyOnDispose()
    {
        using var temp = new TemporaryDirectory();
        var weakRef = CompileRunAndDisposeInIsolatedFrame(temp.Path);

        for (var i = 0; i < 12 && weakRef.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.False(weakRef.IsAlive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CompileRunAndDisposeInIsolatedFrame(string tempRoot)
    {
        var scriptPath = Path.Combine(tempRoot, "Sample.cs");
        File.WriteAllText(scriptPath, ValidScriptSource);
        var source = new TimelineScriptSource("Sample.cs", scriptPath, ValidScriptSource);
        var result = TimelineScriptCompiler.CompileOrLoadFromCache([source], Path.Combine(tempRoot, ".cache"));
        Assert.True(result.Success, string.Join(" | ", result.Diagnostics));

        var compiled = result.Compiled!;
        var weakRef = compiled.CreateLoadContextWeakReference();
        Assert.True(weakRef.IsAlive);

        using (var host = new TimelineScriptHost(
            compiled,
            schedule: null,
            declaredVariables: new HashSet<string>(["script_started"], StringComparer.Ordinal),
            mutationKeys: new HashSet<string>(StringComparer.Ordinal),
            commandNames: new HashSet<string>(["cmd"], StringComparer.Ordinal),
            hotkeyKeys: new HashSet<string>(StringComparer.Ordinal)))
        {
            var frame = MakeCombatFrame(2000, 500);
            host.BeginFrame(in frame, new TimelinePhaseState("p1", 500, 0));
            host.OnFightStart();
            host.OnPhaseEnter("p1");
            host.OnFrame(in frame);
            Assert.Equal(TimelineTruth.True, host.EvaluateCondition("ReadyToCleanse", in frame));
            host.ExecuteAction("DoCleanse", in frame);
            host.EndFrame();
            Assert.Single(host.PendingVariables);
            Assert.Single(host.PendingCommands);
            Assert.True(host.PendingBurstHold);
        }

        return weakRef;
    }

    [Fact]
    public void ValidatorAndLoaderRejectPathTraversalAndCompileAndDriveValidScripts()
    {
        using var dir = new TemporaryDirectory();
        var jobDir = Path.Combine(dir.Path, "Timelines", "jobs", "default", "bard");
        var scriptsDir = Path.Combine(jobDir, "scripts");
        Directory.CreateDirectory(scriptsDir);

        File.WriteAllText(Path.Combine(scriptsDir, "Sample.cs"), ValidScriptSource);
        var jobPath = Path.Combine(jobDir, "test.job.json");

        // 1. 拒绝路径穿越。
        var traversalJson = """
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "scripts": [ "../outside.cs" ]
            }
            """;
        Assert.Throws<FormatException>(() => TimelineDocumentValidator.Validate(traversalJson, jobPath, requireAcrId: true));

        // 2. 合法 scripts[] + script 条件/动作通过校验与 Loader 编译，并可在 Interpreter 中执行。
        var validJson = """
            {
              "schemaVersion": 4,
              "kind": "job",
              "acrId": "bard",
              "variables": [
                { "name": "script_started", "kind": "Bool", "default": false }
              ],
              "scripts": [ "scripts/Sample.cs" ],
              "rules": [
                {
                  "when": { "kind": "script", "entry": "ReadyToCleanse" },
                  "then": [ { "kind": "script", "entry": "DoCleanse" } ],
                  "repeat": "once"
                }
              ]
            }
            """;
        File.WriteAllText(jobPath, validJson);
        TimelineDocumentValidator.Validate(validJson, jobPath, requireAcrId: true);

        var loader = new EncounterTimelineLoader();
        var mutKeys = new HashSet<string>(["burst.on"], StringComparer.Ordinal);
        var cmdNames = new HashSet<string>(["cmd"], StringComparer.Ordinal);
        var hkKeys = new HashSet<string>(StringComparer.Ordinal);
        var actKeys = new HashSet<string>(StringComparer.Ordinal);
        var factNames = new HashSet<string>(StringComparer.Ordinal);
        var owner = PackageSessionKey.Create("bard");

        var loadResult = loader.Load(jobPath, owner, mutKeys, cmdNames, hkKeys, actKeys, factNames);
        Assert.Equal(EncounterTimelineLoadOutcome.Loaded, loadResult.Outcome);
        Assert.NotNull(loadResult.CompiledScript);

        using var host = new TimelineScriptHost(
            loadResult.CompiledScript!,
            loadResult.Publication!.Schedule,
            new HashSet<string>(["script_started"], StringComparer.Ordinal),
            mutKeys,
            cmdNames,
            hkKeys);

        var interpreter = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(loadResult.Publication, owner));

        var frame1 = MakeCombatFrame(1000, elapsedMs: 0);
        interpreter.Tick(in frame1, null, host);
        Assert.Empty(interpreter.DrainDispatched().ToArray());
        host.EndFrame();
        host.ClearBufferedOutputs();

        var frame2 = MakeCombatFrame(1250, elapsedMs: 250);
        interpreter.Tick(in frame2, null, host);
        var dispatched = interpreter.DrainDispatched().ToArray();
        var scriptAction = Assert.IsType<ScriptInvocationAction>(Assert.Single(dispatched));
        Assert.Equal("DoCleanse", scriptAction.Entry);
        host.ExecuteAction(scriptAction.Entry, in frame2);
        host.EndFrame();
        Assert.Equal("cmd", Assert.Single(host.PendingCommands));
    }

    private static CombatFrame MakeCombatFrame(long sampledAtMs, long elapsedMs) =>
        default(CombatFrame) with
        {
            Header = new CombatFrameHeader(sampledAtMs, 1, 1),
            Encounter = new EncounterSnapshot(true, elapsedMs, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100),
            Player = new PlayerSnapshot(1, JobId.Bard, 100, System.Numerics.Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000),
        };

    private sealed class ThrowingTestScript : ITimelineScript
    {
        public int Calls { get; private set; }
        public void OnFightStart(ITimelineScriptContext context) { }
        public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
        public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
        {
            Calls++;
            throw new InvalidOperationException("boom");
        }
        public void OnFightEnd(ITimelineScriptContext context) { }
    }

    private sealed class SlowTestScript(double busySpinMs) : ITimelineScript
    {
        public int Calls { get; private set; }
        public void OnFightStart(ITimelineScriptContext context) { }
        public void OnPhaseEnter(string phaseId, ITimelineScriptContext context) { }
        public void OnFrame(in CombatFrame frame, ITimelineScriptContext context)
        {
            Calls++;
            var target = System.Diagnostics.Stopwatch.GetTimestamp()
                + (long)(busySpinMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
            while (System.Diagnostics.Stopwatch.GetTimestamp() < target)
            {
            }
        }
        public void OnFightEnd(ITimelineScriptContext context) { }
    }
}
