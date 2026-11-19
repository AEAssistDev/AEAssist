using System.Text.Json;

namespace AEAssist4.CombatRoutine.Fidelity;

/// <summary>
/// 保真测试用的职业 id 场景表，从输出目录的 `Scenarios/brd-ids.json` 读取。
/// 换职业时换文件；测试代码只引用语义名，不再散落数字。
/// </summary>
public sealed class JobIds
{
    private static readonly Lazy<JobIds> Lazy = new(Load);

    /// <summary>当前加载的场景表。</summary>
    public static JobIds Current => Lazy.Value;

    private JobIds(Document document)
    {
        Job = document.Job;
        JobId = document.JobId;
        Statuses = document.Statuses;
        Actions = document.Actions;
        Objects = document.Objects;
        FixtureStatuses = document.FixtureStatuses;
        Items = document.Items;
        _actors = document.Actors;
    }

    /// <summary>职业短名（`brd`）。</summary>
    public string Job { get; }

    /// <summary>游戏职业 id。</summary>
    public int JobId { get; }

    /// <summary>状态 id。</summary>
    public StatusTable Statuses { get; }

    /// <summary>动作 id。</summary>
    public ActionTable Actions { get; }

    /// <summary>对象 id（玩家/目标）。</summary>
    public ObjectTable Objects { get; }

    /// <summary>仅夹具使用的状态 id。</summary>
    public FixtureStatusTable FixtureStatuses { get; }

    /// <summary>物品 id。</summary>
    public ItemTable Items { get; }

    private readonly Dictionary<string, Dictionary<string, long>> _actors;

    /// <summary>取某一组夹具里的 actor id；缺失即抛，避免测试静默用 0。</summary>
    public long Actor(string group, string role)
    {
        if (_actors.TryGetValue(group, out var roles) && roles.TryGetValue(role, out var id))
            return id;
        throw new InvalidOperationException($"brd-ids.json 缺少 actors.{group}.{role}");
    }

    private static JobIds Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Scenarios", "brd-ids.json");
        using var stream = File.OpenRead(path);
        var document = JsonSerializer.Deserialize<Document>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
        }) ?? throw new InvalidOperationException($"无法解析 {path}");

        if (document.SchemaVersion != 1)
            throw new InvalidOperationException($"{path}: schemaVersion={document.SchemaVersion}，期望 1");
        if (string.IsNullOrWhiteSpace(document.Job))
            throw new InvalidOperationException($"{path}: job 不能为空");

        return new JobIds(document);
    }

    /// <summary>状态 id 表。</summary>
    public sealed class StatusTable
    {
        public uint CausticBite { get; init; }
        public uint Stormbite { get; init; }
        public uint RagingStrikes { get; init; }
        public uint BattleVoice { get; init; }
        public uint HawksEye { get; init; }
        public uint Barrage { get; init; }
        public uint StraightShotReady { get; init; }
        public uint BlastArrowReady { get; init; }
        public uint ResonantArrowReady { get; init; }
        public uint RadiantEncoreReady { get; init; }
        public uint RadiantFinale { get; init; }
        public uint DamageBuff { get; init; }
        public uint Potion { get; init; }
    }

    /// <summary>动作 id 表。</summary>
    public sealed class ActionTable
    {
        public uint BurstShot { get; init; }
        public uint Burst { get; init; }
        public uint Boulder { get; init; }
        public uint CausticBite { get; init; }
        public uint Stormbite { get; init; }
        public uint IronJaws { get; init; }
        public uint RefulgentArrow { get; init; }
        public uint Ladonsbite { get; init; }
        public uint Bloodletter { get; init; }
        public uint FoeRequiem { get; init; }
        public uint RagingStrikes { get; init; }
        public uint AutoAttack { get; init; }
    }

    /// <summary>对象 id 表。</summary>
    public sealed class ObjectTable
    {
        public long Player { get; init; }
        public long Target { get; init; }
    }

    /// <summary>夹具状态 id 表。</summary>
    public sealed class FixtureStatusTable
    {
        public uint LearnerDamageBuff { get; init; }
    }

    /// <summary>物品 id 表。</summary>
    public sealed class ItemTable
    {
        public uint Potion { get; init; }
    }

    private sealed class Document
    {
        public int SchemaVersion { get; init; }
        public string Job { get; init; } = "";
        public int JobId { get; init; }
        public StatusTable Statuses { get; init; } = new();
        public ActionTable Actions { get; init; } = new();
        public Dictionary<string, Dictionary<string, long>> Actors { get; init; } = [];
        public ObjectTable Objects { get; init; } = new();
        public FixtureStatusTable FixtureStatuses { get; init; } = new();
        public ItemTable Items { get; init; } = new();
    }
}
