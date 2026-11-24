namespace AEAssist4.Config;

/// <summary>框架自动复活允许选择的玩家范围。</summary>
public enum RaiseTargetScope
{
    /// <summary>仅当前小队成员。</summary>
    PartyOnly = 0,
    /// <summary>当前小队或同一团队的成员。</summary>
    PartyAndAlliance = 1,
    /// <summary>游戏允许复活的所有玩家。</summary>
    AllPlayers = 2
}
