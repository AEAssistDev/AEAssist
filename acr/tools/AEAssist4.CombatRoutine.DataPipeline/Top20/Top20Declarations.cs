namespace AEAssist4.CombatRoutine.DataPipeline.Top20;

/// <summary>
/// 冻结的参考集身份声明：每个 set 对应哪场战斗、encounter / zone / patch 各由哪个文件的哪一行声明。
/// 这里的值全部是文件声明，不是从原始缓存复核出来的身份——清单把它们记成 `declared` / `unknown`，
/// 绝不用内部名字（`lindwurm` / `m1s`）推断副本。
/// </summary>
public static class Top20Declarations
{
    /// <summary>默认 schedule 目录（构建期复制进输出的宿主夹具）；`--schedules` 可指向别的目录，用于合成夹具。</summary>
    public static string DefaultSchedules => Path.Combine(AppContext.BaseDirectory, "host-fixtures", "Schedules");

    /// <summary>三个参考集，顺序固定（清单与切分都按这个顺序输出）。</summary>
    public static IReadOnlyList<Top20SetDeclaration> Sets { get; } =
    [
        new Top20SetDeclaration(
            Set: "reference",
            Fight: "lindwurm",
            Encounter: 104,
            Zone: 1327,
            Patch: "7.5",
            ScheduleFileName: "lindwurm.json",
            EncounterLine: 5,
            ZoneLine: 6,
            PatchLine: 7),
        new Top20SetDeclaration(
            Set: "reference-101",
            Fight: "m1s",
            Encounter: 101,
            Zone: 73,
            Patch: null,
            ScheduleFileName: "m1s.json",
            EncounterLine: 5,
            ZoneLine: 6,
            PatchLine: null),
        new Top20SetDeclaration(
            Set: "reference-102",
            Fight: "m2s",
            Encounter: 102,
            Zone: 73,
            Patch: null,
            ScheduleFileName: "m2s.json",
            EncounterLine: 5,
            ZoneLine: 6,
            PatchLine: null),
    ];

    /// <summary>按 set 名取声明；未知 set 返回 null。</summary>
    public static Top20SetDeclaration? Find(string set) =>
        Sets.FirstOrDefault(declaration => string.Equals(declaration.Set, set, StringComparison.Ordinal));
}

/// <summary>一个 set 的冻结声明。`Patch` 为 null 表示该 schedule 文件没有声明 patch。</summary>
public sealed record Top20SetDeclaration(
    string Set,
    string Fight,
    int? Encounter,
    int? Zone,
    string? Patch,
    string ScheduleFileName,
    int EncounterLine,
    int ZoneLine,
    int? PatchLine);
