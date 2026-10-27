using AEAssist.ACR.Shared.Planning;
using Xunit;

namespace AEAssist4.Planner.Tests;

/// <summary>
/// 样本与产物头部（<c>docs/contracts/planner-v1.md</c> "样本与产物"）与
/// 验收契约的硬规则：**哈希不匹配 → 拒绝加载**。
///
/// <para>
/// "拒绝加载"必须是抛异常而不是返回 false：一个可以被忽略的返回值在实践中就是"尽力而为地读下去"，
/// 而头部的全部意义就是不许那样做——用旧机制算出来的标签喂给新模型，训练会看起来一切正常。
/// </para>
/// </summary>
public sealed class PlannerArtifactTests
{
    private const string HashA = "1111111111111111111111111111111111111111111111111111111111111111";
    private const string HashB = "2222222222222222222222222222222222222222222222222222222222222222";
    private const string HashC = "3333333333333333333333333333333333333333333333333333333333333333";
    private const string HashD = "4444444444444444444444444444444444444444444444444444444444444444";

    /// <summary>正常头部通过校验，且四个哈希与版本都能读回。</summary>
    [Fact]
    public void ValidHeaderPassesValidation()
    {
        var header = PlannerArtifactHeader.Create(HashA, HashB, HashC, HashD);

        Assert.Equal(PlannerArtifactHeader.CurrentSchema, header.Schema);
        Assert.Equal(PlannerArtifactHeader.CurrentVersion, header.Version);
        header.Validate();
    }

    /// <summary>schema 不符 → 抛（不是返回 false）。</summary>
    [Fact]
    public void SchemaMismatchIsRejected()
    {
        var header = PlannerArtifactHeader.Create(HashA, HashB, HashC, HashD) with { Schema = "planner-artifact-v0" };
        Assert.Throws<InvalidDataException>(() => header.Validate());
    }

    /// <summary>版本不符 → 抛。</summary>
    [Fact]
    public void VersionMismatchIsRejected()
    {
        var header = PlannerArtifactHeader.Create(HashA, HashB, HashC, HashD) with { Version = 99 };
        Assert.Throws<InvalidDataException>(() => header.Validate());
    }

    /// <summary>任一哈希为空 → 抛（缺一个哈希就无法判断这份产物是按什么算出来的）。</summary>
    [Fact]
    public void EmptyHashIsRejected()
    {
        var header = PlannerArtifactHeader.Create(HashA, HashB, HashC, HashD) with { ModelHash = string.Empty };
        Assert.Throws<InvalidDataException>(() => header.Validate());
    }

    /// <summary>哈希形状必须是 64 位小写十六进制：大写或长度不对都拒绝。</summary>
    [Fact]
    public void HashShapeIsCanonical()
    {
        // 用含字母的哈希来测大小写：纯数字的哈希 ToUpperInvariant 之后不变，测不出东西。
        const string uppercase = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        Assert.Throws<ArgumentException>(() => PlannerArtifactHeader.Create(uppercase, HashB, HashC, HashD));
        Assert.Throws<ArgumentException>(() => PlannerArtifactHeader.Create("abc", HashB, HashC, HashD));

        var header = PlannerArtifactHeader.Create(HashA, HashB, HashC, HashD) with { FactsHash = uppercase };
        Assert.Throws<InvalidDataException>(() => header.Validate());
    }

    /// <summary>同源判定要同时看版本与四个哈希：任一不同都不是同一份产物。</summary>
    [Fact]
    public void MatchesExactlyComparesVersionAndAllHashes()
    {
        var baseline = PlannerArtifactHeader.Create(HashA, HashB, HashC, HashD);
        const string other = "5555555555555555555555555555555555555555555555555555555555555555";

        Assert.True(baseline.MatchesExactly(PlannerArtifactHeader.Create(HashA, HashB, HashC, HashD)));
        Assert.False(baseline.MatchesExactly(baseline with { FactsHash = other }));
        Assert.False(baseline.MatchesExactly(baseline with { MechanicsHash = other }));
        Assert.False(baseline.MatchesExactly(baseline with { ModelHash = other }));
        Assert.False(baseline.MatchesExactly(baseline with { PolicyHash = other }));
        Assert.False(baseline.MatchesExactly(baseline with { Version = 2 }));
    }

    /// <summary>规范串字段顺序固定、空值写成占位而不是省略（省略会让两个不同头部撞成同一个串）。</summary>
    [Fact]
    public void CanonicalStringIsStableAndTotal()
    {
        var header = PlannerArtifactHeader.Create(HashA, HashB, HashC, HashD);
        var canonical = header.ToCanonicalString();

        Assert.Contains("schema=", canonical, StringComparison.Ordinal);
        Assert.Contains("facts=", canonical, StringComparison.Ordinal);
        Assert.Contains("policy=", canonical, StringComparison.Ordinal);
        Assert.Equal(canonical, header.ToCanonicalString());

        // 自哈希是 64 位小写十六进制，且内容变了就变。
        var selfHash = header.ComputeSelfHash();
        Assert.Equal(64, selfHash.Length);
        Assert.NotEqual(selfHash, (header with { ModelHash = HashA }).ComputeSelfHash());
    }

    /// <summary>浮点哈希按 IEEE 位模式：不同表示形式的同一个值必须给出同一个哈希。</summary>
    [Fact]
    public void FloatHashUsesIeeeBits()
    {
        var first = PlannerArtifactHeader.HashOfFloats([1.15f, 2f]);
        var second = PlannerArtifactHeader.HashOfFloats([1.15f, 2f]);
        var different = PlannerArtifactHeader.HashOfFloats([1.15f, 2.0000002f]);

        Assert.Equal(first, second);
        Assert.NotEqual(first, different);
        Assert.Equal(64, first.Length);
    }

    /// <summary>字符串哈希顺序敏感：调用方负责先排序，这里只保证"换序就是不同的哈希"。</summary>
    [Fact]
    public void StringHashIsOrderSensitive()
    {
        var forward = PlannerArtifactHeader.HashOfStrings(["a", "b"]);
        var reversed = PlannerArtifactHeader.HashOfStrings(["b", "a"]);
        Assert.NotEqual(forward, reversed);
        Assert.Equal(forward, PlannerArtifactHeader.HashOfStrings(["a", "b"]));
    }
}
