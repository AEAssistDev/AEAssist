using System.Globalization;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 三条查询的唯一定义处。报告 code 走变量（唯一用户输入，拼串就是注入）；数字是自算整数，
/// 直接写进查询串，绕开 schema 里 `Float`/`[Int]` 的变量类型赌注。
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

    // 一页最多 10000 个事件；`useAbilityIDs: false` 才带 ability 对象（true 只给裸 id）。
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
