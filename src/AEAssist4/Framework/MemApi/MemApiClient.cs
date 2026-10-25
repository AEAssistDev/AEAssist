using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.Di;
using Dalamud.Plugin.Services;

namespace AEAssist4.Framework.MemApi;

// 客户端本地玩家信息 MemApi 适配器。
[Service(typeof(IMemApiClient))]
internal sealed class MemApiClient : IMemApiClient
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
        _clientState.IsLoggedIn
            ? new PlayerInfo(
                _playerState.CharacterName,
                (byte)_playerState.Level,
                ToJobId(_playerState.ClassJob.RowId),
                _playerState.EntityId)
            : null;

    // 当前职业（ClassJob RowId → JobId）：未登录或行数据超出已知职业表时为 null（视为未知，宿主据此跳过职业匹配逻辑）。
    public JobId? CurrentJob => _clientState.IsLoggedIn ? ToJobId(_playerState.ClassJob.RowId) : null;

    // ClassJob RowId → JobId 映射；未知 RowId（新版本新增职业等）归一为 null。
    private static JobId? ToJobId(uint rowId) => Enum.IsDefined(typeof(JobId), rowId) ? (JobId)rowId : null;

    public bool IsDead => _objectTable.LocalPlayer?.CurrentHp <= 0;

    public bool HasTarget => _objectTable.LocalPlayer?.TargetObject != null;
}
