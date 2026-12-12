using AEAssist4.ReleaseTool.Core;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.ReleaseTool;

// 发布工具配置文件：默认值、camelCase/注释解析、密钥与选项的保存往返。
public sealed class ReleaseToolConfigTests
{
    [Fact]
    public void MissingFileReturnsDefaults()
    {
        using var temp = new TemporaryDirectory();
        var config = ReleaseToolConfig.Load(Path.Combine(temp.Path, "missing.json"));

        Assert.Equal(ReleaseToolConfig.DefaultBucket, config.Bucket);
        Assert.Equal(ReleaseToolConfig.DefaultRegion, config.Region);
        Assert.Equal(ReleaseToolConfig.DefaultPrefix, config.Prefix);
        Assert.Empty(config.Packages);
        Assert.False(config.KeepStale);
        Assert.False(config.IncludePdb);
    }

    [Fact]
    public void LoadsCamelCaseConfigWithComments()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "release.json");
        File.WriteAllText(path, """
            {
              // 发布目标
              "bucket": "bucket-1",
              "region": "ap-guangzhou",
              "prefix": "Custom/Release",
              "secretId": "id-1",
              "secretKey": "key-1",
              "source": "Output/Release/OssRelease",
              "acr": "Output/Release/ACR",
              "version": "4.0.0",
              "packages": ["BardAI"],
              "includePdb": true,
              "keepStale": true,
            }
            """);

        var config = ReleaseToolConfig.Load(path);

        Assert.Equal("bucket-1", config.Bucket);
        Assert.Equal("ap-guangzhou", config.Region);
        Assert.Equal("Custom/Release", config.Prefix);
        Assert.Equal("id-1", config.SecretId);
        Assert.Equal("key-1", config.SecretKey);
        Assert.Equal(["BardAI"], config.Packages);
        Assert.True(config.IncludePdb);
        Assert.True(config.KeepStale);
    }

    [Fact]
    public void SaveRoundTripsSecretsAndSelectedPackages()
    {
        using var temp = new TemporaryDirectory();
        var path = Path.Combine(temp.Path, "nested", "release.json");
        var config = new ReleaseToolConfig
        {
            Bucket = "bucket-2",
            SecretId = "id-2",
            SecretKey = "key-2",
            Packages = ["BardAI", "WarriorAI"],
            KeepStale = true,
        };

        config.Save(path);
        var reloaded = ReleaseToolConfig.Load(path);

        Assert.Equal("bucket-2", reloaded.Bucket);
        Assert.Equal("id-2", reloaded.SecretId);
        Assert.Equal("key-2", reloaded.SecretKey);
        Assert.Equal(["BardAI", "WarriorAI"], reloaded.Packages);
        Assert.True(reloaded.KeepStale);
    }
}
