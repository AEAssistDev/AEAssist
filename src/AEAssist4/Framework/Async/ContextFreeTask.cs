using System.Runtime.CompilerServices;

using System.Diagnostics.CodeAnalysis;
namespace AEAssist4.Framework.Async;

// Core 异步出口的返回类型：调用方 await 它时，续体永远不会被拽回调用方线程。
//
// 为什么需要它：BCL 的 Task 默认把续体捕获回当前 SynchronizationContext。框架线程上
// 一旦有同步等待（ACR 热重载就是这么做的），而链上任何一处漏写 ConfigureAwait(false)，
// 续体就会被塞进只在每帧排空的队列、而排空线程正卡在等待里——死锁。CA2007 能强制
// 每一处 await 都写 ConfigureAwait(false)，但它是构建期约定，能被 #pragma 压掉；
// 这个类型的 awaiter 转发到 ConfigureAwait(false)，把“不捕获”变成类型自身的行为。
//
// 保证落在调用点而不是实现点：方法签名返回本类型之后，调用方即使漏写
// ConfigureAwait(false) 也不会捕获上下文，不必逐个调用点去记得。
// 方法体内部的 await 仍归 CA2007 管——BCL 返回什么类型我们改不了。
[AsyncMethodBuilder(typeof(ContextFreeTaskMethodBuilder))]
public readonly struct ContextFreeTask
{
    private readonly Task? _task;

    public ContextFreeTask(Task? task) => _task = task;

    public ContextFreeAwaiter GetAwaiter() => new(_task ?? Task.CompletedTask);

    // 取回底层 Task。只给“先发起、稍后再等”这类场景用（比如测试里刻意制造在途写入）——
    // 一旦拿回裸 Task，捕获与否就重新归调用方管了，所以默认路径应该直接 await 本类型。
    public Task AsTask() => _task ?? Task.CompletedTask;

    // 让“包装一个 BCL 任务”不必写 new：非 async 方法可以直接 return。
    public static implicit operator ContextFreeTask(Task? task) => new(task);
}

// 同上，带返回值。
[AsyncMethodBuilder(typeof(ContextFreeTaskMethodBuilder<>))]
public readonly struct ContextFreeTask<T>
{
    private readonly Task<T>? _task;

    public ContextFreeTask(Task<T>? task) => _task = task;

    public ContextFreeAwaiter<T> GetAwaiter() => new(_task ?? Task.FromResult<T>(default!));

    // 同非泛型版本的说明：默认路径直接 await 本类型，别把裸 Task 拿走。
    public Task<T> AsTask() => _task ?? Task.FromResult<T>(default!);

    public static implicit operator ContextFreeTask<T>(Task<T>? task) => new(task);
}

// awaiter：唯一的要点是 OnCompleted/UnsafeOnCompleted 走 ConfigureAwait(false)。
// IsCompleted 为真时状态机会直接调 GetResult 内联完成，不产生任何跳转。
public readonly struct ContextFreeAwaiter : ICriticalNotifyCompletion
{
    private readonly Task _task;

    public ContextFreeAwaiter(Task task) => _task = task;

    public bool IsCompleted => _task.IsCompleted;

    [SuppressMessage("AEAssist4", "AEAS0010",
    Justification = "Awaiter contract: the compiler calls GetResult only after the task completed or its continuation ran.")]
public void GetResult() => _task.GetAwaiter().GetResult();

    public void OnCompleted(Action continuation) => _task.ConfigureAwait(false).GetAwaiter().OnCompleted(continuation);

    public void UnsafeOnCompleted(Action continuation) => _task.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(continuation);
}

// 泛型版 awaiter：同上，把 `Task<T>` 的结果原样取出，续体同样不回到捕获上下文。
public readonly struct ContextFreeAwaiter<T> : ICriticalNotifyCompletion
{
    private readonly Task<T> _task;

    public ContextFreeAwaiter(Task<T> task) => _task = task;

    public bool IsCompleted => _task.IsCompleted;

    [SuppressMessage("AEAssist4", "AEAS0010",
    Justification = "Awaiter contract: the compiler calls GetResult only after the task completed or its continuation ran.")]
public T GetResult() => _task.GetAwaiter().GetResult();

    public void OnCompleted(Action continuation) => _task.ConfigureAwait(false).GetAwaiter().OnCompleted(continuation);

    public void UnsafeOnCompleted(Action continuation) => _task.ConfigureAwait(false).GetAwaiter().UnsafeOnCompleted(continuation);
}

// 下面的 builder 只是让 async 方法能直接写 `async ContextFreeTask Foo()`，
// 省掉“外层包一层 + 内层 private async Task 实现”的样板。它不影响上下文捕获——
// 捕获由每个 await 自己的 awaiter 决定，所以方法体内部依旧受 CA2007 约束。
public struct ContextFreeTaskMethodBuilder
{
    private AsyncTaskMethodBuilder _builder;

    public static ContextFreeTaskMethodBuilder Create() => default;

    public ContextFreeTask Task => new(_builder.Task);

    public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        => _builder.Start(ref stateMachine);

    public void SetStateMachine(IAsyncStateMachine stateMachine) => _builder.SetStateMachine(stateMachine);

    public void SetResult() => _builder.SetResult();

    public void SetException(Exception exception) => _builder.SetException(exception);

    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion
        where TStateMachine : IAsyncStateMachine
        => _builder.AwaitOnCompleted(ref awaiter, ref stateMachine);

    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion
        where TStateMachine : IAsyncStateMachine
        => _builder.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);
}

// 泛型版 builder：与上面的非泛型版是同一个机制，只是方法返回带类型的结果。
public struct ContextFreeTaskMethodBuilder<T>
{
    private AsyncTaskMethodBuilder<T> _builder;

    public static ContextFreeTaskMethodBuilder<T> Create() => default;

    public ContextFreeTask<T> Task => new(_builder.Task);

    public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
        => _builder.Start(ref stateMachine);

    public void SetStateMachine(IAsyncStateMachine stateMachine) => _builder.SetStateMachine(stateMachine);

    public void SetResult(T result) => _builder.SetResult(result);

    public void SetException(Exception exception) => _builder.SetException(exception);

    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion
        where TStateMachine : IAsyncStateMachine
        => _builder.AwaitOnCompleted(ref awaiter, ref stateMachine);

    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion
        where TStateMachine : IAsyncStateMachine
        => _builder.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);
}
