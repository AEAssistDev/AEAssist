using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 三条查询的唯一定义处。两处故意的选择：
///
///  * 报告 code 走变量（`$code: String!`）——它是唯一由用户输入的字符串，拼进查询串就是注入；
///  * 数字直接写进查询串（`%FIGHT%` 这类标记替换）——v2 的 `startTime`/`endTime` 在 schema 里是
///   `Float`，`fightIDs` 是 `[Int]`，声明变量类型时要赌对，写死数字则完全绕开这个问题。
///   数字是我们自己算出来的整数，没有注入面（ffreplay 对全部参数都用替换，这里只对数字用）。
/// </summary>
public static class FflogsQueries
{
    /// <summary>报告的所有战斗。</summary>
    public const string Fights = """
        query Fights($code: String!) {
          reportData {
            report(code: $code) {
              title
              fights {
                id
                name
                startTime
                endTime
                kill
              }
            }
          }
        }
        """;

    /// <summary>报告的所有 actor（用来找诗人自己的 actor id）。</summary>
    public const string Actors = """
        query Actors($code: String!) {
          reportData {
            report(code: $code) {
              masterData {
                actors {
                  gameID
                  id
                  name
                  subType
                  type
                }
              }
            }
          }
        }
        """;

    // 一页最多 10000 个事件；`includeResources` 要位置/血量，`useAbilityIDs: false` 才带 ability 对象
    // （`true` 会给裸 id，名字与图标都得自己查）。
    private const string EventsTemplate = """
        query Events($code: String!) {
          reportData {
            report(code: $code) {
              events(
                fightIDs: [%FIGHT%],
                startTime: %START%,
                endTime: %END%,
                limit: 10000,
                includeResources: true,
                useAbilityIDs: false
              ) {
                data
                nextPageTimestamp
              }
            }
          }
        }
        """;

    /// <summary>构造一页事件查询（数字按不变文化写，避免小数点/逗号随机器变）。</summary>
    public static string Events(int fightId, long startTime, long endTime) => EventsTemplate
        .Replace("%FIGHT%", fightId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("%START%", startTime.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("%END%", endTime.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
