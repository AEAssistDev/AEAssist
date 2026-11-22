# 真机训练假人测试：装前检查与读数顺序

在真机（装了 FFXIV 的机器）上测 ACR 打训练假人时，能拿到三类读数，用途不同：

| 想知道 | 用哪个 | 落点 |
|---|---|---|
| **现在这个值是多少** / 上一次裁决是什么 | 调试接口（只读 RPC） | 回环 HTTP，发现文件 `Log/debug-rpc.json` |
| **刚才那几秒发生了什么** | 世界探针（`WORLD` 日志）+ 主日志 | `Log/Log-*.log` |
| 离线复现同一段战斗 | 模拟器 | `Output/<Config>/Log/Simulator/Log-*.log` |

前两项的字段级说明在 [aeassist-diagnose 技能](../.dsh/skills/aeassist-diagnose/SKILL.md) 与 [world-probe.md](world-probe.md)；本文只讲**装到真机之前该验什么**。

## 一、构建产物必须是这一份

```powershell
dotnet build AEAssist4.sln -c Release -p:Platform=x64
```

- `Output/Release/AEAssist4/AEAssist4/AEAssist4.dll` 是 Core，`Output/Release/AEAssist4/` 下是 Loader。
- 插件目录里的 `AEAssist4.dll` 修改时间必须晚于最后一次改源码；启动行 `AEAssist4 initialized ... buildUtc:` 就是它的构建时间，`logDir:` 是实际加载目录。**dll 比源码旧时，探针一行都不会有**。
- 改了 codegen 输入（诗人包的动作表 `acr/src/AEAssist4.JobPack.Bard/BardActionTable.cs`）就得重跑生成，否则 Fidelity 的 `FactsReconciliationTests` 会红（工具输出不带配置段，永远是 `Output/Tools/`）：

  ```powershell
  dotnet Output/Tools/BardAI.Trainer/AEAssist4.BardAI.Trainer.dll facts-export --out=artifacts/codegen/facts.json
  dotnet Output/Tools/JobFacts.Codegen/AEAssist4.JobFacts.Codegen.dll --generate --in=artifacts/codegen/facts.json --out=acr/src/AEAssist4.JobPack.Bard/Generated/Facts.g.cs
  ```

  生成后 `GeneratedFacts.FactsHash` 会变，`test/AEAssist4.Simulation/Profiles/brd-research-7x-l100.json` 的 `facts.factsHash` 必须同步，否则每个用 profile 的测试都会抛 `ProfileNotCalibratedException`。

## 二、装到真机前先跑 `tools/debug-rpc-preflight.ps1`

```powershell
# 插件已经在跑（真机或本机模拟器），自动找发现文件
powershell -NoProfile -ExecutionPolicy Bypass -File tools/debug-rpc-preflight.ps1

# 明确指定插件目录
powershell -NoProfile -ExecutionPolicy Bypass -File tools/debug-rpc-preflight.ps1 -BaseDir "$env:APPDATA\XIVLauncherCN\plugin\AEAssist4"

# 手边没有跑着的宿主：自己起一个 --combat-run 模拟器当靶子（脚本用完会关掉它并还原配置）
powershell -NoProfile -ExecutionPolicy Bypass -File tools/debug-rpc-preflight.ps1 -SelfTest
```

它只读，唯一的写端点是 `POST /loglevel`（改到 debug 再改回原级别）。退出码 `0` = 全绿、`1` = 有不符合项、`3` = 找不到发现文件（端点没在跑）。**全绿时它打印的最后一行是 `ALL OK`**。

检查项与判据：

| 检查 | 期望 | 不符合意味着 |
|---|---|---|
| `GET /where` 无令牌 | 401 | 令牌校验松了 |
| `GET /where`（header / `?token=`） | 200，且列出 `actions`、`identity`、`frame`、`state`、`window`、`scheduler`、`verdicts`、`config`、`stats`、`runtime` | section 注册缺项 |
| `POST /where` | 405 | 方法校验被绕成 404 |
| `/query?path=identity` | 200，`rotationKey` / `jobId` / `diagnosticsEnabled` | ACR 没选中或诊断没开 |
| `/query?path=verdicts` | 200（诊断开时）；关时 404，且 `/snapshot` 的 `failures` 里记 `verdicts` = `NotPublished` | 见下 |
| `/query?path=stats` | 200，含 `gcdBaseMs` / `gcdDurationMs` / `skillSpeed` | 属性读不到 |
| `/query?path=frame.noSuchField` | 404 + `availableKeys` | 投影层的键枚举坏了 |
| `/snapshot` | 200，含 `failures` / `truncatedSections` | 投影器坏了 |
| `Host: evil.example` | 403 `forbidden-host` | DNS rebinding 防护没起作用 |

`-SelfTest` 会临时把 `%TEMP%\AEAssist4Sim\config.json` 的 `DebugRpc.Enabled` 打开，结束时还原——这是模拟器宿主读的那份配置，**不要把它当成"已经配好了"**。

## 三、真机上的两个开关

| 开关 | 位置 | 默认 | 生效时间 |
|---|---|---|---|
| **调试接口** | 设置窗口「调试接口」段 →「启用调试接口」 | 关 | 当帧（切勾就 `Start()`/`Stop()`，不用重载插件） |
| **世界探针** | 设置窗口「世界探针」段 →「记录世界探针日志」 | 开 | 当帧（每帧重读配置） |

- 调试接口的端口默认 `27183`，**不做端口扫描**。发现文件不存在就是"没有端点"，别去猜端口——扫到的可能是别人的端口，那是看起来成功的错答案。
- 环境变量 `AEASSIST_PROBE=0` 会整份关掉探针，且优先于配置。真机上先确认没有这个变量。
- 两个开关的理由与字段细节见 [world-probe.md](world-probe.md) 与 `src/AEAssist4/Framework/AGENTS.md`。

## 四、开测前 60 秒的自检清单

1. `Output/<Config>/AEAssist4/AEAssist4/AEAssist4.dll` 的时间戳是刚才那次构建（不是上次的）。
2. 日志目录里有当天的 `Log-*.log`，且**第一行之后**能看到 `AEAssist4 initialized ... buildUtc:`。
3. 日志里**没有** `World probe is not registered`（有它 = DI 生成物没带 `IWorldProbe`，探针整份静默）。
4. 日志里有 `ACR heartbeat`（只要它不出现，每帧管线就没跑，先解决 ACR 加载/启用）。
5. 设置窗口里「调试接口」勾上后，`Log/debug-rpc.json` 出现（里面有 `url` / `token` / `pid`）；一分钟内不会自己消失。
6. 跑一遍 `tools/debug-rpc-preflight.ps1`，看到 `ALL OK`。
7. 进战斗（打训练假人也要真的 in combat）后 `/query?path=identity.diagnosticsEnabled` 是 `true`；`/query?path=verdicts` 的 `sequence` 每打出一发就增加。

## 五、测完怎么读

1. 打 2~3 分钟训练假人，覆盖：正常循环、断歌、切目标、出射程、手动关爆发/关 DoT（如果要在真机上验那些开关）。
2. 先看 `/snapshot` 的 `failures`，确认 `verdicts` 不是 `NotPublished`。
3. 再看 `verdicts.lastSubmitFailure` 的 `code`，那是"想动但没动"的直接答案；`lastNoDecision` 的 `rulesDecided`/`rulesEvaluated` 是"没想法"的答案。
4. 最后用探针日志做逐字段对照：

   ```powershell
   # 真机那份：-LogPath 指向插件目录的日志（不给会在 Output/ 下找最新一份，那是模拟器的）
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/probe-report.ps1 `
     -LogPath "$env:APPDATA\XIVLauncherCN\plugin\AEAssist4\Log\Log-2026110801.log"

   # 与模拟器那份并排比：-Compare 是"另一边"，-LogPath 是主侧
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/probe-report.ps1 `
     -LogPath '<真机日志>' -Compare 'Output\Release\Log\Simulator'
   ```

   `-LogPath` 吃文件、目录（取目录下 `Log-*.log`）或通配；字段含义见 [world-probe.md](world-probe.md)。

## 六、常见"看起来坏了"其实是正常的

- **没有 `debug-rpc.json`**：端点没起（开关没勾、插件刚退出）。退出时会删这个文件，所以残留的那份来自被强杀的进程——`tools/debug-rpc-preflight.ps1` 会按 `pid` 判死活并跳过它。
- **`/query` 回 503 `framework-thread-timeout`**：帧循环卡住了 2 秒以上，不是端点坏了。转去看 `verdicts.frameSequence` / `lastFrameAtMs` 有没有在动。
- **`/query` 回 429 `busy`**：并发超过 4 个。第 5 个直接回，不入队——这是"太忙"，与"卡住"是两件事。
- **日志里少了某几行**：主日志是 async sink，缓冲区满时**静默丢行**（`WriteTo.Async` 默认 `blockWhenFull: false`）。裁决寄存器就是为这个准备的：日志丢行时它仍是最后一次的值。
- **`stats.skillSpeed` 是 `null`**：帧上的属性读不到；`gcdDurationMs` 仍然可用，它就是游戏算出来的结果。
