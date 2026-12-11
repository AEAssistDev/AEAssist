using System.Runtime.CompilerServices;

using System.Diagnostics.CodeAnalysis;
namespace AEAssist4.Framework.Async;

// Core 异步出口返回类型：await 时经 ConfigureAwait(false) 脱离同步上下文，避免被捕获回框架线程导致同步等待死锁。
[AsyncMethodBuilder(typeof(ContextFreeTaskMethodBuilder))]
public readonly struct ContextFreeTask
{
    private readonly Task? _task;

    public ContextFreeTask(Task? task) => _task = task;

    public ContextFreeAwaiter GetAwaiter() => new(_task ?? Task.CompletedTask);

    // 仅供测试或延迟 await 使用；拿回裸 Task 后上下文捕获与否由调用方自行负责。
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

// 使 async ContextFreeTask 方法可直接编译；方法体内部的 await 仍受 CA2007 约束。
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
