# FF14 国服术语核对

ACR 包里的技能名、状态名、歌曲名最终都会显示给用户，写错会直接显示在界面上。这份文档记的是**怎么查国服官方译名**——换职业、加技能、升客户端版本时照着做。

国服译名以官方为准。**包是 100 级**，所以技能名一律用满级名：`毒咬箭` 64 级升级成 `烈毒咬箭`、`风蚀箭` 升级成 `狂风蚀箭`——写低级名等于写错名。

| 写错的 | 官方 | 说明 |
|---|---|---|
| 重型射击 | **强力射击** | |
| 铁颚箭 | **伶牙俐齿** | |
| 暗影箭 | **影噬箭** | |
| 顶点箭 | **绝峰箭** | |
| 拉冬箭 / 广域群射 | **百首龙牙箭** | 「广域群射」是旧技能 Wide Volley 的名字，7.0 之后没有这个动作 |
| 辉光返场 | **光明神的返场余音** | 「返场余音」当简称照用 |
| 旅人之歌 / 旅神 / 旅神之歌 | **放浪神的小步舞曲** | Wanderer 国服叫「放浪神」；「旅神」是社区叫法 |
| 追星箭 | **完美音调** | Pitch Perfect |
| 毒咬 | **烈毒咬箭** | Caustic Bite 的 64 级名（低级名是毒咬箭） |
| 风咬 / 风蚀箭 | **狂风蚀箭** | Stormbite 的 64 级名 |
| 侧风箭 | **侧风诱导箭** | |
| 神速歌 | **军神的赞美歌** | |
| 灵声 | **灵魂之声** | 量谱上的 Soul Voice |
| 灵泉 | **尾声** | Coda：每首歌给一种，光明神的最终乐章按种类数加层 |
| 贤人 | **贤者** | |
| 再生 | **内丹** | |
| 保持距离 | **亲疏自行** | |
| 擦头 / 擦足 / 擦腿 | **伤头 / 伤足 / 伤腿** | |

已确认无误的：直线射击、辉煌箭、爆发射击、爆破箭、共鸣箭、绝峰箭、影噬箭、九天连箭、碎心箭、伶牙俐齿、完美音调、纷乱箭、诗心、量谱、尾声。

**这些错译名已经进了 `TermGlossaryTests` 的黑名单**（`test/AEAssist4.CombatRoutine.Tests/DocsNets/TermGlossaryTests.cs`）：写回活树会直接红，不用靠人眼复查。本文件自己在那张网的排除清单里——它必须写出错译名才能说明该改成什么。

## 权威来源

**`ff14.huijiwiki.com/wiki/Action:{actionId}` 的页面标题就是国服官方译名。** 它按 action id 一技能一页，标题直接来自游戏数据——目前没找到比它更可靠的来源。

查法：

- 查 `Action:{id}` + 英文名 + `huijiwiki`，**搜索结果的标题就是答案**。别读摘要正文：它是转述，会出错（下面"不可信来源"里那三处冲突全是摘要错、标题对）。
- **一次只查一个 id。** 一条查询里塞多个 `Action:` id 搜不到东西，必须一条一条来。
- 批量（比如开新职业一次几十条）就派几个并行 agent 分头查，每个只回一张 `id | 英文 | 中文名 | 置信度 | 来源` 表——不然几十份搜索结果会淹掉上下文。

### 给 AI agent 的备注

这台机器上 **WebFetch 对任何域名都失败**（`Unable to verify if domain is safe to fetch`，连 `example.com` 都一样），上面这些页面直接抓不到，只能走 WebSearch。所以：

- 先花一次 WebFetch 试一下当前是否仍然取不到，失败就立刻转 WebSearch，别挨个域名重试。
- 要精确事实时**取结果标题，不取摘要**。
- 抓不到原文就明说"这个来源我拿不到"，别把搜索摘要当原文引用——让人决定是贴内容还是换条路。

## 按 id 查，不按名字查

同一个中文名可能对应多个技能，而且**不一定是你要的那个**：

- `Action:17123` 也叫「强力射击」，但不是诗人的那个（诗人的是 `Action:97`）。
- `Action:29393` 的「绝峰箭」是 PvP 变体，PvE 的是 `Action:16496`。
- `Action:2877` 的「伤腿击」是 PvP 变体，PvE 的腿击是 `Action:7554`。

所以永远先拿到 id 再查名。id 在包里本来就有：`src/AEAssist.ACR.BardAI/Ai/Valuation/BardActions.cs` 的 `Defs` 表把每个动作的 `CanonicalId` 写成常量。

## 不可信来源

| 来源 | 问题 | 实际撞到的 |
|---|---|---|
| NGA 帖子 | 社区简称、暂译，跟官方名不一样 | 「龙咬箭」（官方 百首龙牙箭）、「光明神的重奏」（官方 光明神的返场余音）、「碎心击」（官方 碎心箭） |
| 台服官网 `ffxiv.com.tw` | 繁体，且部分词条停在旧版 | 「束缚」对应官方的「伤足」 |
| 搜索结果摘要 | 转述，会张冠李戴 | 上面三处冲突全是它错、维基页面标题对 |
| 模拟器的假数据 | `test/AEAssist4.Simulator/DalamudMock/MockMemApiData.cs:26` 那几张名字表是**编出来给界面用的 mock**，不是译名来源 | 它把「直线射击」挂在 id 3617 上，而直线射击是 98（`src/AEAssist.ACR.BardAI/Ai/Valuation/BardActions.cs` 的 `Defs`） |

**有歧义时看官方译名的成体系性。** 官方的名字往往成套：「伤头 / 伤足 / 伤腿」是一套，「光明神的最终乐章 / 光明神的返场余音」是一套。凑不成套的那个，大概率是社区叫法。

## 改一个名字要顺带扫的地方

只改 `loc/*.json` 里的那一条，界面和注释就会互相矛盾。同一批要一起看的：

- **派生的界面标签**：歌曲名被多处复用——`src/AEAssist.ACR.BardAI/loc/zh-CN.json` 里的歌序候选项、控件标签与起手标签都用同一批歌名/技能名。
- **热键标签**：`src/AEAssist.ACR.BardAI/loc/zh-CN.json` 里嵌了技能名的热键标签。
- **代码里的中文注释**：`src/AEAssist.ACR.BardAI/BardAiSettings.cs`、`src/AEAssist.ACR.BardAI/Ai/Valuation/BardActions.cs` 都拿技能名当了说明词。注释要口语化，但**名字得是官方那个**——不能因为"注释随便写写"就留着错译名。
- **文档**：包自己的 `AGENTS.md`、根 `AGENTS.md`、`docs/` 下提到该技能的地方。

改完扫一遍被替换的写法确认清零（排除输出目录与归档）：

```bash
grep -rn "重型射击\|铁颚\|追星箭\|旅神\|风咬\|侧风箭\|广域群射\|灵声\|灵泉\|神速歌" \
  --include=*.json --include=*.cs --include=*.md . \
  | grep -v "^./Output" | grep -v "/bin/" | grep -v "/obj/" | grep -v "openspec/changes/archive"
```

**`openspec/changes/archive/` 下的旧词是归档，不要改**——改它等于改写记录。

## 谁在兜底

- **译名黑名单**：`TermGlossaryTests`（`test/AEAssist4.CombatRoutine.Tests/DocsNets/TermGlossaryTests.cs`）的 `Banned` 表里有本文件列出的每一个错译名，写回 `docs`/`src`/`test`/`openspec`/`.github` 会直接红。加新词就加一条 `BannedTerm(错的, 对的, 为什么)`；正则形态的（比如「毒咬」要放过「烈毒咬箭」）用第四参数。
- **哪些东西它不校验**：`BardAiLocalizationCoverageTests`（`test/AEAssist4.CombatRoutine.Tests/Authoring/BardAiLocalizationCoverageTests.cs`）只断言两份语言表的键集合一致、声明表用到的键都有词条。**它不校验译文对不对**——把「强力射击」写成「重型射击」照样全绿。所以黑名单那张网是唯一的手动兜底，译名的正确性仍然靠上面那套来源核对。
