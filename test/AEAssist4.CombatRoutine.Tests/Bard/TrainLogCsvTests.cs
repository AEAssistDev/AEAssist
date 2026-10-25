using System.Text;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// S6b：训练日志的 CSV 序列化（`CsvTable`）与 `eval --fail-below` 的可选门。
/// 钉的两个缺陷：
/// 1. 旧日志行是 22 个 `string.Format` 字段 + 5 个手工带前导逗号的 ruler 列，少一个逗号只会让
///    `raw_potency` 与 `ruler_mean` 粘成一个字段（`28410287.8`），表头仍是 27 列；
/// 2. `eval` 恒返回 0，CI 与脚本没法拿它当门。
/// </summary>
public class TrainLogCsvTests
{
    [Fact]
    public void AddRowRejectsRowsWithTooFewOrTooManyFields()
    {
        var table = new CsvTable("generation", "best", "mean");

        // 少一列（旧 bug 的形状：某处少了一个逗号）与多一列都在 **AddRow** 当场抛，消息里带期望列数。
        var missing = Assert.Throws<InvalidOperationException>(() => table.AddRow("0", "1"));
        Assert.Contains("expected 3", missing.Message, StringComparison.Ordinal);

        var extra = Assert.Throws<InvalidOperationException>(() => table.AddRow("0", "1", "2", "3"));
        Assert.Contains("expected 3", extra.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FieldsWithCommasQuotesAndNewlinesRoundTripToTwentySevenFields()
    {
        // 列名就是训练日志的那 27 个：表头与行由同一份列名维护，所以行永远是 27 段。
        Assert.Equal(27, TrainCommand.TrainLogColumns.Length);
        var table = new CsvTable(TrainCommand.TrainLogColumns);
        var values = new string[27];
        Array.Fill(values, "0");
        values[0] = "a,b";            // 逗号：不转义就会多切一段
        values[5] = "say \"hi\"";     // 双引号：内部的 " 要写成 ""
        values[9] = "line1\r\nline2"; // 换行：不包引号就会把一行切成两行
        table.AddRow(values);

        var writer = new StringWriter();
        table.WriteTo(writer);
        var records = ParseCsv(writer.ToString());

        Assert.Equal(2, records.Count);                             // 表头 + 1 行
        Assert.Equal(TrainCommand.TrainLogColumns, records[0]);          // 表头按列名原样，27 列
        Assert.Equal(27, records[1].Length);                        // 含特殊字符的行仍切回 27 段
        Assert.Equal("a,b", records[1][0]);
        Assert.Equal("say \"hi\"", records[1][5]);
        Assert.Equal("line1\r\nline2", records[1][9]);
        Assert.Equal("0", records[1][26]);
    }

    [Fact]
    public void FailBelowParsesAndGatesTheSuiteScore()
    {
        var options = CliOptions.Parse(["eval", "--fail-below=29614"]);

        // 命令行给的门限原样解析出来（CultureInfo.InvariantCulture）。
        Assert.Equal(29_614d, options.FailBelow.GetValueOrDefault(-1));

        // 判门是**严格小于**：29 613.99 判不合格，29 614 / 29 614.02 通过。
        Assert.Equal(1, EvalCommand.FailBelowExitCode(options.FailBelow, 29_613.99));
        Assert.Equal(0, EvalCommand.FailBelowExitCode(options.FailBelow, 29_614));
        Assert.Equal(0, EvalCommand.FailBelowExitCode(options.FailBelow, 29_614.02));

        // 不给 `--fail-below`：`eval` 仍恒返回 0（可选门是 opt-in）。
        Assert.Equal(0, EvalCommand.FailBelowExitCode(null, 0));
    }

    // 最小的 CSV 切分：引号内的 `,` / CR / LF 不算分隔符，`""` 还原成一个 `"`。
    // 只服务上面那条断言，不做通用解析器。
    private static List<string[]> ParseCsv(string text)
    {
        var records = new List<string[]>();
        var fields = new List<string>();
        var builder = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character != '"')
                {
                    builder.Append(character);
                }
                else if (index + 1 < text.Length && text[index + 1] == '"')
                {
                    builder.Append('"');
                    index++;
                }
                else
                {
                    quoted = false;
                }

                continue;
            }

            switch (character)
            {
                case '"':
                    quoted = true;
                    break;
                case ',':
                    fields.Add(builder.ToString());
                    builder.Clear();
                    break;
                case '\r':
                    break; // CRLF 的 CR 丢掉（换行由 LF 收尾）
                case '\n':
                    fields.Add(builder.ToString());
                    builder.Clear();
                    records.Add([.. fields]);
                    fields.Clear();
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return records;
    }
}
