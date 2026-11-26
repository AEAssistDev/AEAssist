using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Fidelity;

// `fflogs-v2-*` 的离线读缓存路径：整份数据集已在磁盘上时不该再要凭据，缓存未命中才要求凭据。
// 用 `FflogsRawCache.Write` 铺最小数据集、清空 `FFLOGS_CLIENT_ID`/`FFLOGS_CLIENT_SECRET`，走 `FflogsV2Command.Run` 公开入口。
[Collection(ConsoleCaptureCollection.Name)]
public sealed class FflogsOfflineReadTests
{
    private const string Report = "OfflineProbe1";
    private static readonly int Fight = (int)JobIds.Current.Actor("fflogsOffline", "fight");
    private static readonly int Bard = (int)JobIds.Current.Actor("fflogsOffline", "bard");

    // 一份刚好够导入器跑完的最小数据集：这里钉的是「要不要凭据」，不是读数。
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

    // 缓存 + 无凭据 ⇒ 必须成功（凭据检查只能发生在 `cache.Read` 之后）。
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

    // 没有缓存又没有凭据 ⇒ 退出码 2，报错要说明去哪拿；下载路径仍然必须要求凭据。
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

    // 只有部分文件的目录必须当成「没有缓存」（`FflogsRawCache` 的既有约定：半份数据比没有数据危险）。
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

    // 临时目录 + 环境变量隔离：`FflogsCredentials.Load` 读进程级环境变量，不清空就测不出「无凭据」。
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
