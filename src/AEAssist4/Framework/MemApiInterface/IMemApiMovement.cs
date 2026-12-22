using System.Numerics;

namespace AEAssist4.Framework.MemApi;

/// <summary>客户端角色移动操作模式。</summary>
public enum MovementControlMode : byte
{
    /// <summary>未知或不可读。</summary>
    Unknown = 0,
    /// <summary>标准模式（角色随镜头转向，后退降速）。</summary>
    Standard = 1,
    /// <summary>传统模式（相对镜头自由八向移动）。</summary>
    Legacy = 2
}

/// <summary>角色合法移动输入控制与运动状态读取 MemApi 接口（严禁瞬移/写坐标，默认不抢占直至显式启用）。</summary>
public interface IMemApiMovement
{
    /// <summary>当前本地移动控制器是否处于接管激活状态（默认 false，未显式启用不抢占输入）。</summary>
    bool IsOverrideActive { get; }

    /// <summary>当前本地期望移动方向（世界坐标水平单位向量）；未激活时为 null。</summary>
    Vector3? DesiredDirection { get; }

    /// <summary>当前本地期望目标点（世界坐标）；未设置目标点或未激活时为 null。</summary>
    Vector3? DesiredDestination { get; }

    /// <summary>启用移动控制并沿指定世界方向向量（XZ 平面）持续移动；零向量等价于停止。</summary>
    void MoveInDirection(Vector3 worldDirection);

    /// <summary>启用移动控制并向指定世界目标点直线移动，到达容差内自动停止。</summary>
    void MoveTowards(Vector3 worldDestination, float arrivalToleranceYalms = 0.3f);

    /// <summary>立即停止本地移动控制并释放输入接管（便于与 Navex 安全互斥交接）。</summary>
    void Stop();

    /// <summary>触发一次合法跳跃动作（通用动作 Jump）；成功发起返回 true。</summary>
    bool TryJump();

    /// <summary>读取玩家当前水平移动速度（雅尔姆/秒）；不可读时返回 null。</summary>
    float? GetMovementSpeed();

    /// <summary>读取客户端当前角色移动操作模式（标准/传统）；不可读时返回 <see cref="MovementControlMode.Unknown"/>。</summary>
    MovementControlMode GetMovementMode();

    /// <summary>检测玩家当前是否正在按下手动移动键（WASD/方向键/自动奔跑/双键前行），用于用户手动抢占仲裁。</summary>
    bool IsUserManualOverrideActive();
}
