using System.Linq;
using AEAssist4.Analyzers;
using AEAssist4.Framework.Async;
using Microsoft.CodeAnalysis;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Analyzers;

/// <summary>
/// 验证 AEAS0010（生产禁用并发/阻塞）与 AEAS0011（生产禁用互斥与线程局部状态）的精确符号匹配与防漏检边界。
/// </summary>
public sealed class ConcurrencyAndSharedStateAnalyzerTests
{
    private static readonly MetadataReference CoreAssemblyRef =
        MetadataReference.CreateFromFile(typeof(ContextFreeTask).Assembly.Location);

    [Fact]
    public async Task Aeas0010_ReportsAllAwaiterGetResultVariants()
    {
        const string source = """
            using System.Threading.Tasks;

            public sealed class Sample
            {
                public int Run()
                {
                    Task.CompletedTask.GetAwaiter().GetResult();
                    _ = Task.FromResult(1).GetAwaiter().GetResult();
                    Task.CompletedTask.ConfigureAwait(false).GetAwaiter().GetResult();
                    _ = Task.FromResult(2).ConfigureAwait(false).GetAwaiter().GetResult();
                    ValueTask.CompletedTask.GetAwaiter().GetResult();
                    _ = new ValueTask<int>(3).GetAwaiter().GetResult();
                    ValueTask.CompletedTask.ConfigureAwait(false).GetAwaiter().GetResult();
                    return new ValueTask<int>(4).ConfigureAwait(false).GetAwaiter().GetResult();
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoConcurrencyInProductionAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        Assert.Equal(8, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(NoConcurrencyInProductionAnalyzer.DiagnosticId, d.Id));
    }

    [Fact]
    public async Task Aeas0010_ReportsExplicitAndImplicitObjectCreationIncludingThreadLocal()
    {
        const string source = """
            using System.Threading;

            public sealed class Sample
            {
                private readonly ThreadLocal<int> _tl1 = new ThreadLocal<int>();
                private readonly ThreadLocal<string> _tl2 = new();
                private readonly CancellationTokenSource _cts = new();

                public void Use()
                {
                    _ = _tl1;
                    _ = _tl2;
                    _ = _cts;
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoConcurrencyInProductionAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(NoConcurrencyInProductionAnalyzer.DiagnosticId, d.Id));
    }

    [Fact]
    public async Task Aeas0010_AllowsContextFreeTaskAndValueTaskClosedGenerics_ReportsBareTaskAndAsyncLambdas()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using AEAssist4.Framework.Async;

            public sealed class Sample
            {
                public async ContextFreeTask Allowed1() => await ValueTask.CompletedTask;
                public async ContextFreeTask<int> Allowed2() => await new ValueTask<int>(1);
                public async ValueTask Allowed3() => await ValueTask.CompletedTask;
                public async ValueTask<string> Allowed4() => await new ValueTask<string>("ok");

                public void AllowedLambdas()
                {
                    Func<ValueTask> f1 = async () => await ValueTask.CompletedTask;
                    Func<ValueTask<int>> f2 = async () => await new ValueTask<int>(1);
                    Func<ContextFreeTask<int>> f3 = async () => await new ValueTask<int>(2);
                    _ = (f1, f2, f3);
                }

                public async Task BadMethod() => await ValueTask.CompletedTask;
                public async void BadVoidMethod() => await ValueTask.CompletedTask;

                public void BadCallables()
                {
                    async Task BadLocal() => await ValueTask.CompletedTask;
                    Func<Task> badParenLambda = async () => await ValueTask.CompletedTask;
                    Func<int, Task<int>> badSimpleLambda = async x => { await ValueTask.CompletedTask; return x; };
                    Action badAnonMethod = async delegate { await ValueTask.CompletedTask; };
                    Func<Task> badLocalRef = BadLocal;
                    _ = (badLocalRef, badParenLambda, badSimpleLambda, badAnonMethod);
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoConcurrencyInProductionAnalyzer(),
            source,
            TestContext.Current.CancellationToken,
            CoreAssemblyRef);

        Assert.Equal(6, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(NoConcurrencyInProductionAnalyzer.DiagnosticId, d.Id));
    }

    [Fact]
    public async Task Aeas0010_ReportsTaskCompletionSourceTimersTimerAndContinueWith()
    {
        const string source = """
            using System.Threading.Tasks;

            public sealed class Sample
            {
                private readonly TaskCompletionSource _tcs = new();
                private readonly TaskCompletionSource<int> _tcsT = new TaskCompletionSource<int>();
                private readonly System.Timers.Timer _timer = new System.Timers.Timer(100);

                public Task Run()
                {
                    _ = _tcs;
                    _ = _tcsT;
                    _ = _timer;
                    _ = Task.CompletedTask.ContinueWith(_ => { });
                    return Task.FromResult(1).ContinueWith(t => t.Result);
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoConcurrencyInProductionAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        // 3 object creations (TaskCompletionSource, TaskCompletionSource<int>, System.Timers.Timer)
        // + 2 ContinueWith calls + 1 t.Result member access = 6 diagnostics.
        Assert.Equal(6, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(NoConcurrencyInProductionAnalyzer.DiagnosticId, d.Id));
    }

    [Fact]
    public async Task Aeas0011_ReportsAsyncLocalThreadLocalSystemLockAndConcurrentCollections()
    {
        const string source = """
            using System;
            using System.Collections.Concurrent;
            using System.Threading;

            public sealed class Sample
            {
                [ThreadStatic]
                private static int _ts;

                private readonly AsyncLocal<int> _asyncLocal = new();
                private readonly Lock _gate = new();
                public ThreadLocal<string> Slot { get; } = new();

                public void Run(object obj)
                {
                    lock (obj)
                    {
                        _ts++;
                    }

                    using var scope = _gate.EnterScope();
                    _asyncLocal.Value = 1;
                    _ = Slot.Value;
                    var dict = new ConcurrentDictionary<int, int>();
                    dict.TryAdd(1, 2);
                    UseLock(new Lock());
                }

                private static void UseLock(Lock l) => _ = l;
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoSharedMutableStateAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        // ThreadStatic + _asyncLocal 字段 + _gate 字段 + Slot 属性 + lock 语句 + _gate.EnterScope + _asyncLocal.Value
        // + Slot.Value + dict 局部变量 + dict.TryAdd + new Lock() 独立对象创建 + UseLock(Lock l) 参数声明
        Assert.Equal(12, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(NoSharedMutableStateAnalyzer.DiagnosticId, d.Id));
    }

    [Fact]
    public async Task Aeas0011_AllowsVolatileAndInterlockedImmutableSnapshotPublishing()
    {
        const string source = """
            using System.Threading;

            public sealed class Sample
            {
                private string _snapshot = "a";

                public string Swap(string next)
                {
                    var current = Volatile.Read(ref _snapshot);
                    Volatile.Write(ref _snapshot, next);
                    return Interlocked.Exchange(ref _snapshot, current);
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoSharedMutableStateAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task Aeas0011_ReportsStaticAutoPropertyWithMutableCollectionStaticCtorLambdaAndMutableInterfaces()
    {
        const string source = """
            using System.Collections.Generic;

            public sealed class Sample
            {
                private static Dictionary<int, int> AutoProp { get; } = new();
                private static readonly IDictionary<int, int> InterfaceField = new Dictionary<int, int>();
                private static int _counter;

                static Sample()
                {
                    System.Action a = () => _counter++;
                    a();
                }

                public void Use()
                {
                    AutoProp[1] = 2;
                    InterfaceField[1] = 2;
                }
            }
            """;

        var diagnostics = await AnalyzerTestHarness.RunAnalyzerAsync(
            new NoSharedMutableStateAnalyzer(),
            source,
            TestContext.Current.CancellationToken);

        // AutoProp (static mutable property) + InterfaceField (IDictionary) + _counter (mutated in static ctor lambda)
        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal(NoSharedMutableStateAnalyzer.DiagnosticId, d.Id));
    }
}
