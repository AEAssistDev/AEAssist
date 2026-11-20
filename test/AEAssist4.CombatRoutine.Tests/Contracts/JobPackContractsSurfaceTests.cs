using AEAssist4.JobPack;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 职业包 ABI 的公开面快照。规则与 `ContractsSurfaceTests` 完全同一套（同一份渲染器、同一份
// 归一化与差异说明），守的也同一件事："按旧契约编译的 `*.jobpack.dll` 还能不能跑"。
// 删成员、改签名、改枚举值、把只读形状的新字段挪成主构造参数都会改到下面渲染出来的行；
// 纯加法同样会让它失败——那是故意的，基线的 diff 就是"这次扩大了 ABI 面"的可见证据。
//
// 与宿主契约快照分两个文件、两个显式重生成入口：两份 ABI 的生命周期不同（职业包契约与
// `AEAssist4.CombatRoutine.Contracts` 各自独立抽仓），基线混在一起会让"这次动了哪半边"读不出来。
public sealed class JobPackContractsSurfaceTests
{
    private const string BaselineFileName = "JobPackContractsSurface.txt";

    // 断言路径：永不写文件。基线不存在就是失败，不给"顺手生成一份"的余地。
    [Fact]
    public void PublicSurfaceMatchesTheBaseline()
    {
        var actual = ContractSurface.Render(typeof(IJobPack).Assembly);
        var path = ContractSurface.BaselinePath(BaselineFileName);
        Assert.True(File.Exists(path),
            $"职业包契约面基线不存在：{path}。用下面这条命令重生成：\n{ContractSurface.JobPackRegenerationCommand}");
        var expected = ContractSurface.Normalize(File.ReadAllText(path));
        Assert.True(expected == actual,
            ContractSurface.DescribeDifference(expected, actual, path, ContractSurface.JobPackRegenerationCommand));
    }

    // 常规 `dotnet test` 不可能改动被跟踪的文件：断言路径跑一遍后，基线的字节与 mtime 都必须一字未动。
    [Fact]
    public void TheBaselineIsNotTouchedByANormalRun()
    {
        var path = ContractSurface.BaselinePath(BaselineFileName);
        Assert.True(File.Exists(path), $"职业包契约面基线不存在：{path}。");
        var bytes = File.ReadAllBytes(path);
        var written = File.GetLastWriteTimeUtc(path);

        PublicSurfaceMatchesTheBaseline();

        Assert.Equal(bytes, File.ReadAllBytes(path));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    // 重生成路径：只在显式点名时跑（`-explicit only`，命令见 `AEAssist4.JobPack.Contracts/AGENTS.md`）。
    // 写完立刻自证"落盘的就是刚渲染的那份"；基线真的变了时它照样把新基线写下来，但当场变红——
    // 写下去的那份只是证据，得人 review 之后连同测试改动一起提交。
    [Fact(Explicit = true)]
    public void RegeneratingTheJobPackBaselineWritesTheSameContent()
    {
        var actual = ContractSurface.Render(typeof(IJobPack).Assembly);
        var path = ContractSurface.BaselinePath(BaselineFileName);
        var previous = File.Exists(path) ? ContractSurface.Normalize(File.ReadAllText(path)) : null;

        File.WriteAllText(path, actual);

        // 防半截写入：落盘的内容必须就是刚才渲染的那份。
        Assert.Equal(actual, ContractSurface.Normalize(File.ReadAllText(path)));

        // 基线原本不存在时没有"变了"可言，这一趟只是补一份；存在时就必须与渲染结果一致。
        if (previous is not null)
        {
            Assert.True(previous == actual,
                $"基线已按当前职业包契约面重写：{path}\n"
                + "下面是这次重生成改掉的形状，确认无误后连同测试改动一起提交，再跑一遍就绿了。\n"
                + ContractSurface.DescribeDifference(previous, actual, path, ContractSurface.JobPackRegenerationCommand));
        }
    }
}
