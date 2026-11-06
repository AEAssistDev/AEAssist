using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// `fflogs-v2-*` 的**离线读缓存**路径：整份数据集已经在磁盘上时，不该再要凭据。
//
// 存在的理由是一个真缺陷：凭据原来在 `cache.Read` **之前**加载（`FflogsV2Command` 第 99 行 vs
// 第 113 行），于是"重新分类、重算脚本、校对读数"这些最常见的用法——它们一个请求都不发——
// 也必须先有一对可用的 client id/secret。而 `FflogsV2Command` 自己的头部第三条约定写的是
// "缓存命中就一个请求都不发"，两者对不上。
//
// 这一组跑的是**真的缓存目录**：用 `FflogsRawCache.Write` 铺一份最小数据集，然后走
// `FflogsV2Command.Run` 的公开入口，并**刻意清空 `FFLOGS_CLIENT_ID`/`FFLOGS_CLIENT_SECRET`**。
// 有缓存就必须成功，没缓存就必须拿到退出码 2 且不搬栈。
public sealed class FflogsOfflineReadTests
{
    private const string Report = "OfflineProbe1";
    private static readonly int Fight = (int)JobIds.Current.Actor("fflogsOffline", "fight");
    private static readonly int Bard = (int)JobIds.Current.Actor("fflogsOffline", "bard");

    // 一份刚好够导入器跑完的最小数据集：一个诗人的 cast、一个 boss 的 actor 行。
    // 不追求"像真的"——这里钉的是"要不要凭据"，不是读数。
    private static FflogsCachedDataset Minimal()
    {
        var meta = new FflogsDatasetMeta
        {
            ReportCode = Report,
            FightId = Fight,
            Realm = "cn",
            StartTime = 0,
            EndTime = 60_000,
            DurationMs = 60_000,
            BardActorId = Bard,
            EventCount = 2,
            FetchedAtUtc = DateTimeOffset.UnixEpoch,
        };

        var actors = new List<FflogsActor>
        {
            new() { Id = Bard, Name = "Probe Bard", SubType = "Bard" },
            new() { Id = 12, Name = "Probe Boss", SubType = "Boss" },
        };

        var events = new List<FflogsEvent>
        {
            new()
            {
                Timestamp = 1_000,
                Type = "cast",
                SourceId = Bard,
                TargetId = 12,
                Ability = new FflogsAbility { Guid = 7_406, Name = "Heavy Shot" },
            },
            new()
            {
                Timestamp = 3_000,
                Type = "cast",
                SourceId = Bard,
                TargetId = 12,
                Ability = new FflogsAbility { Guid = 7_407, Name = "Straight Shot" },
            },
        };

        return new FflogsCachedDataset(meta, actors, events);
    }

    // 缓存 + 无凭据 ⇒ 必须成功。这条在改成"先读缓存"之前是红的（退出码 2）。
    [Fact]
    public void ACachedDatasetIsReadableWithoutCredentials()
    {
        using var fixture = new CacheFixture();
        fixture.Seed(Minimal());

        var output = new StringWriter();
        var error = new StringWriter();
        var exitCode = fixture.RunWithNoCredentials(
            ["fflogs-v2-import", "--report=" + Report, "--fight=" + Fight.ToString(), "--actor=" + Bard.ToString()],
            output,
            error);

        Assert.True(
            exitCode == 0,
            $"reading a cached dataset still demanded credentials: exit={exitCode} stderr={error}");
        Assert.Contains("cached=yes", output.ToString(), StringComparison.Ordinal);
    }

    // 没有缓存又没有凭据 ⇒ 退出码 2，且报错要说明"去哪拿"（不是搬栈）。
    // 这条挡住"把凭据检查整个删掉"这种修法——下载路径仍然必须要求凭据。
    [Fact]
    public void AMissingCacheStillDemandsCredentials()
    {
        using var fixture = new CacheFixture();

        var error = new StringWriter();
        var exitCode = fixture.RunWithNoCredentials(
            ["fflogs-v2-import", "--report=" + Report, "--fight=" + Fight.ToString(), "--actor=" + Bard.ToString()],
            new StringWriter(),
            error);

        Assert.Equal(2, exitCode);
        Assert.Contains("credentials are missing", error.ToString(), StringComparison.Ordinal);
    }

    // 一份**只有部分文件**的目录必须被当成"没有缓存"（`FflogsRawCache` 的既有约定：
    // 半份数据比没有数据危险）。这里顺带钉住"缺文件不要凭据报错以外的东西"。
    [Fact]
    public void APartialCacheDirectoryCountsAsNoCache()
    {
        using var fixture = new CacheFixture();
        var directory = Path.Combine(fixture.Root, Report, "f" + Fight.ToString());
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "meta.json"), "{}");

        var error = new StringWriter();
        var exitCode = fixture.RunWithNoCredentials(
            ["fflogs-v2-import", "--report=" + Report, "--fight=" + Fight.ToString(), "--actor=" + Bard.ToString()],
            new StringWriter(),
            error);

        Assert.Equal(2, exitCode);
    }

    // 临时目录 + 环境变量隔离。`FflogsCredentials.Load` 读的是进程级环境变量，
    // 而这台机器上可能真的配了凭据——不清空就测不出"无凭据"这件事，且会污染同一进程里的其他用例。
    private sealed class CacheFixture : IDisposable
    {
        private readonly string? _savedId;
        private readonly string? _savedSecret;

        public CacheFixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "aeassist-offline-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            _savedId = Environment.GetEnvironmentVariable(FflogsCredentials.ClientIdVariable);
            _savedSecret = Environment.GetEnvironmentVariable(FflogsCredentials.ClientSecretVariable);
            Environment.SetEnvironmentVariable(FflogsCredentials.ClientIdVariable, null);
            Environment.SetEnvironmentVariable(FflogsCredentials.ClientSecretVariable, null);
        }

        public string Root { get; }

        public void Seed(FflogsCachedDataset dataset) => new FflogsRawCache(Root).Write(dataset);

        public int RunWithNoCredentials(string[] args, StringWriter output, StringWriter error)
        {
            var savedOut = Console.Out;
            var savedError = Console.Error;
            try
            {
                Console.SetOut(output);
                Console.SetError(error);
                // `--out` 指到临时缓存根，`--out-dir` 也指到临时目录：整条路径一个字节都不碰 artifacts/。
                return FflogsV2Command.Run(args[0], [.. args, "--out=" + Root, "--out-dir=" + Path.Combine(Root, "import")]);
            }
            finally
            {
                Console.SetOut(savedOut);
                Console.SetError(savedError);
            }
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable(FflogsCredentials.ClientIdVariable, _savedId);
            Environment.SetEnvironmentVariable(FflogsCredentials.ClientSecretVariable, _savedSecret);
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清不掉不影响断言。
            }
        }
    }
}
