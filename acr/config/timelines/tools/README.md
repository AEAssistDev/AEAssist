# 时间轴数据再生成脚本

这些脚本把 `acr/config/timelines/` 下的数据从 FFLogs 与国服游戏数据重新生成。**从仓库根目录执行**。

## 前置

1. 构建校验器：`dotnet build acr/tools/AEAssist4.Timeline.Validator -c Release -p:Platform=x64`（产物 `Output/Tools/Timeline.Validator/`）。
2. FFLogs OAuth 凭据：`config/local/fflogs.json`（`init` 子命令可写）。
3. 国服游戏数据导出：`Output/Tools/Timeline.Validator/AEAssist4.Timeline.Validator.dll lumina-export <输出路径>`（需要本机 FFXIV 国服客户端），默认读到 `artifacts/timeline-gen/lumina.json`。
4. 草稿与缓存目录 `artifacts/timeline-gen/{drafts,final,cache,jobs-work}`（gitignore，脚本自建）。

## 一键

```bash
bash acr/config/timelines/tools/regenerate.sh
```

## 分步

| 步骤 | 脚本 | 说明 |
|---|---|---|
| 1 | `gen-encounters.sh <tag> <slug...>` | FFLogs 采样生成副本草稿；可多 tag 并行；读 `../fights.tsv` |
| 2 | `finalize.py <out> <fights.json> <lumina.json> <slug> <draft>` | 剔除普攻、250ms 同技能去重、同名 1s 合并、中文名/读条补全 |
| — | `merge-m12s.py` | 把 M12S 的 P1/P2 两份草稿合并为完整副本轴 |
| 3 | `stage.py` | 校验通过的副本轴归档到 `encounters/<分类>/` |
| 4 | `genjobs.py <enc...>` | 按 `job-profiles/*.json` 排职业轴，L3 回修后归档到 `jobs/<分类>/<acrId>/` |
| 5 | `apply_guides.py` | 把 `guides/*.md` 的来源 URL 回填到各 `.job.json` 的 `evidence` |
| 6 | `render_jobs.py` / `gen_summary.py` | 生成 `reports/<slug>.md` 与 `reports/summary.md` |
| 7 | `verify_archive.py` | 全量复检（副本 L1/L2、职业轴 L1–L3） |

`fixjob.py` 是 `genjobs.py` 内部的 L3 回修器：以校验器的 `L3-CD-CONFLICT` / `L3-DAMAGE-TYPE-MISMATCH` / `L3-EFFECTIVE-AGAINST-MISMATCH` 作为口径，删除冲突的减伤条目直到通过。
