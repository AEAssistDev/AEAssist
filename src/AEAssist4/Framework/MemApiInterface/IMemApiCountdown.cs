namespace AEAssist4.Framework.MemApi;
// 倒计时 MemApi 接口。

public interface IMemApiCountdown
{
    /// <summary>开怪倒计时是否激活</summary>
    bool IsActive();
    /// <summary>倒计时剩余时间</summary>
    float TimeRemaining();
    /// <summary>倒计时已流逝时间</summary>
    float Timer();
}
