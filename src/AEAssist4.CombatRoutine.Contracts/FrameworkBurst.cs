namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>框架提供的爆发控制，可作为 mutation 绑定目标或时间轴设置动作。</summary>
public static class FrameworkBurst
{
    public const string Enable = "burst.on";
    public const string Disable = "burst.off";

    public static bool IsMutation(string key) => key is Enable or Disable;
}
