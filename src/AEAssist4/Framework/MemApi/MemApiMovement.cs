using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace AEAssist4.Framework.MemApi;

/// <summary>
/// 角色合法移动输入控制适配器（严禁 SetPos 瞬移；默认不激活、不启用 Hook，显式启用后经合法移动输入驱动，
/// 并在 Stop() 时立刻禁用 RMIWalk Hook 以与 Navex 保持互斥友好）。
/// </summary>
[Service(typeof(IMemApiMovement))]
[SuppressMessage("AEAssist4", "AEAS0010",
    Justification = "RMIWalk hook executes on the game main thread; no background threads or blocking waits are used.")]
internal sealed unsafe class MemApiMovement(
    IGameInteropProvider interop,
    IObjectTable objectTable,
    ICommandManager commandManager,
    IKeyState keyState) : IMemApiMovement, IDisposable
{
    // FFXIV 角色基础移动速度常量（雅尔姆/秒）。
    private const float BaseRunSpeedYalms = 6.0f;
    private const float WalkSpeedYalms = 2.4f;
    private const float SprintSpeedMultiplier = 1.3f;
    private const float PelotonSpeedMultiplier = 1.2f;
    private const uint SprintStatusId = 50;
    private const uint PelotonStatusId = 1199;
    private const uint JumpGeneralActionId = 2;

    // RMIWalk（地面合法移动输入结算函数）签名；扫描不到时自动退化为合法转向 + /automove。
    private const string RmiWalkSignature = "E8 ?? ?? ?? ?? 80 7B 3E 00 48 8D 3D";

    private delegate void RmiWalkDelegate(
        void* self,
        float* sumLeft,
        float* sumForward,
        float* sumTurnLeft,
        byte* haveBackwardOrStrafe,
        byte* a6,
        byte bAdditiveUnk);

    private Hook<RmiWalkDelegate>? _rmiWalkHook;
    private bool _rmiWalkAttempted;
    private bool _fallbackAutoMoveActive;
    private bool _overrideActive;
    private bool _userManualInputInHook;
    private Vector3? _desiredDirection;
    private Vector3? _desiredDestination;
    private float _arrivalToleranceYalms = 0.3f;
    private bool _disposed;

    public bool IsOverrideActive => _overrideActive;

    public Vector3? DesiredDirection => _overrideActive ? _desiredDirection : null;

    public Vector3? DesiredDestination => _overrideActive ? _desiredDestination : null;

    public void MoveInDirection(Vector3 worldDirection)
    {
        if (_disposed)
            return;

        var flat = new Vector3(worldDirection.X, 0f, worldDirection.Z);
        if (!float.IsFinite(flat.X) || !float.IsFinite(flat.Z) || flat.LengthSquared() < 1e-6f)
        {
            Stop();
            return;
        }

        _desiredDestination = null;
        _desiredDirection = Vector3.Normalize(flat);
        ActivateMovementControl(_desiredDirection.Value);
    }

    public void MoveTowards(Vector3 worldDestination, float arrivalToleranceYalms = 0.3f)
    {
        if (_disposed)
            return;

        if (!float.IsFinite(worldDestination.X) || !float.IsFinite(worldDestination.Y) || !float.IsFinite(worldDestination.Z))
        {
            Stop();
            return;
        }

        var tol = float.IsFinite(arrivalToleranceYalms) ? Math.Clamp(arrivalToleranceYalms, 0.05f, 10f) : 0.3f;
        var player = objectTable.LocalPlayer;
        if (player is not null)
        {
            var delta = new Vector3(worldDestination.X - player.Position.X, 0f, worldDestination.Z - player.Position.Z);
            if (delta.LengthSquared() <= tol * tol)
            {
                Stop();
                return;
            }
            _desiredDirection = Vector3.Normalize(delta);
        }
        else
        {
            _desiredDirection = null;
        }

        _desiredDestination = worldDestination;
        _arrivalToleranceYalms = tol;
        ActivateMovementControl(_desiredDirection);
    }

    public void Stop()
    {
        _overrideActive = false;
        _desiredDirection = null;
        _desiredDestination = null;
        _userManualInputInHook = false;

        if (_rmiWalkHook is { IsEnabled: true })
            _rmiWalkHook.Disable();

        if (_fallbackAutoMoveActive)
        {
            _fallbackAutoMoveActive = false;
            try
            {
                commandManager.ProcessCommand("/automove off");
            }
            catch (Exception)
            {
                // 离线或命令通道不可用时静默忽略。
            }
        }
    }

    public bool TryJump()
    {
        if (_disposed || objectTable.LocalPlayer is not { Address: not 0 })
            return false;

        try
        {
            var am = ActionManager.Instance();
            if (am == null)
                return false;
            return am->UseAction(ActionType.GeneralAction, JumpGeneralActionId);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public float? GetMovementSpeed()
    {
        var player = objectTable.LocalPlayer;
        if (player is null)
            return null;

        var isWalking = false;
        try
        {
            if (Control.StaticAddressPointers.pInstance != null)
            {
                var control = Control.Instance();
                if (control != null)
                    isWalking = control->IsWalking;
            }
        }
        catch (InvalidOperationException)
        {
            // 脱离游戏进程时沿用默认奔跑速度估计。
        }

        if (isWalking)
            return WalkSpeedYalms;

        var speed = BaseRunSpeedYalms;
        if (player.Address != 0 && NativeBattleStatuses.TryRead(player.Address, out var statuses))
        {
            foreach (ref readonly var status in statuses.Status)
            {
                if (status.StatusId == SprintStatusId)
                    return BaseRunSpeedYalms * SprintSpeedMultiplier;
                if (status.StatusId == PelotonStatusId)
                    speed = MathF.Max(speed, BaseRunSpeedYalms * PelotonSpeedMultiplier);
            }
        }

        return speed;
    }

    public MovementControlMode GetMovementMode()
    {
        try
        {
            if (ConfigModule.MemberFunctionPointers.GetValueByIndex == null)
                return MovementControlMode.Unknown;

            var config = ConfigModule.Instance();
            if (config == null)
                return MovementControlMode.Unknown;

            var value = config->GetValueByIndex((int)ConfigOption.MoveMode, 0);
            return value switch
            {
                0 => MovementControlMode.Standard,
                1 => MovementControlMode.Legacy,
                _ => MovementControlMode.Unknown
            };
        }
        catch (InvalidOperationException)
        {
            return MovementControlMode.Unknown;
        }
    }

    public bool IsUserManualOverrideActive()
    {
        if (_userManualInputInHook)
            return true;

        try
        {
            if (InputManager.StaticAddressPointers.pInstance != null
                && InputManager.MemberFunctionPointers.GetInputStatus != null)
            {
                var input = InputManager.Instance();
                if (input != null)
                {
                    if (input->GetInputStatus(InputCode.MOVE_FORE)
                        || input->GetInputStatus(InputCode.MOVE_BACK)
                        || input->GetInputStatus(InputCode.MOVE_LEFT)
                        || input->GetInputStatus(InputCode.MOVE_RIGHT)
                        || input->GetInputStatus(InputCode.MOVE_STRIFE_L)
                        || input->GetInputStatus(InputCode.MOVE_STRIFE_R))
                    {
                        return true;
                    }
                }
            }

            if (InputManager.StaticAddressPointers.pGetMouseButtonHoldState != null)
            {
                var mouse = *InputManager.StaticAddressPointers.pGetMouseButtonHoldState;
                if ((mouse & (InputManager.MouseButtonHoldState.Left | InputManager.MouseButtonHoldState.Right))
                    == (InputManager.MouseButtonHoldState.Left | InputManager.MouseButtonHoldState.Right))
                {
                    return true;
                }
            }
        }
        catch (InvalidOperationException)
        {
            // 原生输入管理器不可用时回退到按键服务检查。
        }

        return keyState[VirtualKey.W]
            || keyState[VirtualKey.A]
            || keyState[VirtualKey.S]
            || keyState[VirtualKey.D]
            || keyState[VirtualKey.UP]
            || keyState[VirtualKey.DOWN]
            || keyState[VirtualKey.LEFT]
            || keyState[VirtualKey.RIGHT];
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        Stop();
        _disposed = true;
        if (_rmiWalkHook is not null)
        {
            _rmiWalkHook.Dispose();
            _rmiWalkHook = null;
        }
    }

    private void ActivateMovementControl(Vector3? initialDirection)
    {
        _overrideActive = true;
        if (EnsureRmiWalkHook())
        {
            if (_rmiWalkHook is { IsEnabled: false })
                _rmiWalkHook.Enable();
            return;
        }

        // Hook 不可用时的合法降级路径：仅调整面向 + 开关 /automove，绝不直接改写坐标。
        if (initialDirection is { } dir)
        {
            TryFaceDirection(dir);
            if (!_fallbackAutoMoveActive)
            {
                _fallbackAutoMoveActive = true;
                try
                {
                    commandManager.ProcessCommand("/automove on");
                }
                catch (Exception)
                {
                    _fallbackAutoMoveActive = false;
                }
            }
        }
    }

    private bool EnsureRmiWalkHook()
    {
        if (_rmiWalkHook is not null)
            return true;
        if (_rmiWalkAttempted)
            return false;

        _rmiWalkAttempted = true;
        try
        {
            var hook = interop.HookFromSignature<RmiWalkDelegate>(RmiWalkSignature, OnRmiWalk);
            if (!NativeCaptureMemory.IsExecutable(hook.Address))
            {
                hook.Dispose();
                return false;
            }
            _rmiWalkHook = hook;
            return true;
        }
        catch (Exception ex)
        {
            CoreLogger.Warning($"MemApiMovement RMIWalk hook unavailable, falling back to facing+automove: {ex.Message}");
            return false;
        }
    }

    private void OnRmiWalk(
        void* self,
        float* sumLeft,
        float* sumForward,
        float* sumTurnLeft,
        byte* haveBackwardOrStrafe,
        byte* a6,
        byte bAdditiveUnk)
    {
        var hook = _rmiWalkHook;
        if (hook is null)
            return;

        hook.Original(self, sumLeft, sumForward, sumTurnLeft, haveBackwardOrStrafe, a6, bAdditiveUnk);

        if (!_overrideActive || sumLeft == null || sumForward == null || sumTurnLeft == null)
            return;

        // 优先尊重用户手动按键输入，检测到任何原始输入立即让权。
        var userInput = MathF.Abs(*sumLeft) > 0.01f || MathF.Abs(*sumForward) > 0.01f || MathF.Abs(*sumTurnLeft) > 0.01f;
        _userManualInputInHook = userInput;
        if (userInput)
            return;

        Vector3? dir = _desiredDirection;
        if (_desiredDestination is { } dest)
        {
            var player = objectTable.LocalPlayer;
            if (player is null)
            {
                Stop();
                return;
            }

            var delta = new Vector3(dest.X - player.Position.X, 0f, dest.Z - player.Position.Z);
            if (delta.LengthSquared() <= _arrivalToleranceYalms * _arrivalToleranceYalms)
            {
                Stop();
                return;
            }

            dir = Vector3.Normalize(delta);
            _desiredDirection = dir;
        }

        if (dir is not { } worldDir)
            return;

        if (!TryComputeCameraRelativeInput(worldDir, out var left, out var forward))
            return;

        *sumLeft = left;
        *sumForward = forward;
        *sumTurnLeft = 0f;
        if (haveBackwardOrStrafe != null)
            *haveBackwardOrStrafe = 0;
    }

    private bool TryComputeCameraRelativeInput(Vector3 worldDir, out float sumLeft, out float sumForward)
    {
        sumLeft = 0f;
        sumForward = 0f;

        try
        {
            if (Control.StaticAddressPointers.pInstance == null)
                return false;
            var cameraManager = CameraManager.Instance();
            var camera = cameraManager != null ? cameraManager->GetActiveCamera() : null;
            if (camera == null)
                return false;

            var view = (Matrix4x4)camera->SceneCamera.ViewMatrix;
            // 视图矩阵右轴为 (M11, M31)，前轴（相机视线水平投影）为 (-M13, -M33)。
            var camForward = new Vector2(-view.M13, -view.M33);
            if (camForward.LengthSquared() < 1e-6f)
                return false;
            camForward = Vector2.Normalize(camForward);
            // 左手/右手水平左向量（面向 camForward 时向左旋转 90 度）。
            var camLeft = new Vector2(camForward.Y, -camForward.X);

            var target = new Vector2(worldDir.X, worldDir.Z);
            var len = target.Length();
            if (len < 1e-6f)
                return false;
            target /= len;

            sumForward = Math.Clamp(Vector2.Dot(target, camForward), -1f, 1f);
            sumLeft = Math.Clamp(Vector2.Dot(target, camLeft), -1f, 1f);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void TryFaceDirection(Vector3 worldDir)
    {
        var player = objectTable.LocalPlayer;
        if (player is null || player.Address == 0)
            return;

        var rad = MathF.Atan2(worldDir.X, worldDir.Z);
        if (!float.IsFinite(rad))
            return;
        rad %= 2f * MathF.PI;
        if (rad < 0f)
            rad += 2f * MathF.PI;

        ((Character*)player.Address)->SetRotation(rad);
    }
}
