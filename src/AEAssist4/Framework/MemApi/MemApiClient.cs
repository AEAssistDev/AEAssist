using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using Dalamud.Plugin.Services;

namespace AEAssist4.Framework.MemApi;

// 客户端本地玩家信息 MemApi 适配器。
[Service(typeof(IMemApiClient))]
public sealed class MemApiClient : IMemApiClient
{
    private readonly IClientState _clientState;
    private readonly IPlayerState _playerState;
    private readonly IObjectTable _objectTable;

    public MemApiClient(IClientState clientState, IPlayerState playerState, IObjectTable objectTable)
    {
        _clientState = clientState;
        _playerState = playerState;
        _objectTable = objectTable;
    }

    public bool IsLoggedIn => _clientState.IsLoggedIn;

    public PlayerInfo? LocalPlayer =>
        _clientState.IsLoggedIn && _objectTable.LocalPlayer is { } player
            ? new PlayerInfo(
                _playerState.CharacterName,
                (byte)_playerState.Level,
                ToJobId(player.ClassJob.RowId),
                _playerState.EntityId)
            : null;

    // 切图和登录期间 PlayerState 可能保留旧职业；与战斗帧一样只认当前本地角色。
    public JobId? CurrentJob => _clientState.IsLoggedIn && _objectTable.LocalPlayer is { } player
        ? ToJobId(player.ClassJob.RowId)
        : null;

    private static JobId? ToJobId(uint rowId) => Enum.IsDefined((JobId)rowId) ? (JobId)rowId : null;

    public bool IsDead => _objectTable.LocalPlayer?.CurrentHp <= 0;

    public bool HasTarget => _objectTable.LocalPlayer?.TargetObject != null;
}
