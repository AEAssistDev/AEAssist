# Trust v3 副本机制与流式 NPC 副本流程覆盖矩阵

本文档由 `tools/AEAssist4.TrustScriptGen` 的 `audit` 门禁（Gate 5）自动生成，汇总 14 分区剧本包（`trust-packs/`）的离线 Roslyn 转译基线、标准组件直编覆盖、8 大绝境战深度精修状态、103 个四人本流式 C# 流程及旧版 `TrustConfig` 净化融合统计。

## 一、总体基线统计

| 指标 | 数值 |
|---|---:|
| 扫描外部只读源目录数 | 642 |
| 扫描外部只读 `.cs` 源文件数 | 3234 |
| 分区剧本包数（`trust-packs/`） | 14 |
| 生成 Boss 机制模块总数（`EncounterModule`） | 1366 |
| 非 `(0, 0)` 精确 `ArenaCenter` 模块数 | 1074 / 1366 (78.6%) |
| 标准组件直编映射总数（33+ 家族） | 12073 |
| 自定义组件骨架总数（含保底事件监听） | 2346 |
| 深度 AI 精修完成模块数（8 大绝境战含 10Hz/150ms 仿真） | 8 |
| 待深度 AI 精修模块数（其余零式/高难自定义逻辑） | 933 |
| 含跨阶段持久状态模块数（`KeepOnPhaseChange` / `PersistentObjectTracker` / `Blackboard`） | 25 |
| 四人本流式 C# 流程总数（`DungeonFlowModule`） | 103 |
| 已融合旧版 `TrustConfig` 语义的四人本数（总净化 38 地图） | 36 |
| 旧版配置强制剔除项（SetPos/TriggerLines / `|Y|>=200` / 内联 C#） | 491 / 782 / 2 |

## 二、自动验收门禁结果（Gate 1–3）

| 门禁 | 状态 | 校验详情 |
|---|---|---|
| Gate 1（安全与规范审计） | PASS | 扫描 1481 个 `.cs`；0 `SetPos`、0 `System.IO`/`Net`/`Threading`、0 `unsafe`、0 非法中文字面量、100% 顶层中文 XML 注释 |
| Gate 2（事实保真审计） | PASS | 1366/1366 模块 `PrimaryDataId`/`GroupId`/`ArenaBounds` 匹配；11017 个标准组件 `ActionId` 实参保真；103/103 四人本流程匹配 |
| Gate 3（跨阶段依赖审计） | PASS | 25/25 跨阶段模块全部声明 `KeepOnPhaseChange = true` / `PersistentObjectTracker` 且黑板读写成对 |

## 三、14 分区剧本包明细

| # | 剧本包 | Boss 模块数 | 标准组件直编 | 自定义骨架 | 待 AI 精修模块 | 跨阶段模块 | 四人本流程 | 旧配置融合 |
|---:|---|---:|---:|---:|---:|---:|---:|---:|
| 1 | `TrustPack.ARR.Dungeons` | 94 | 410 | 38 | 37 | 0 | 31 | 7 |
| 2 | `TrustPack.HW.Dungeons` | 78 | 444 | 58 | 49 | 0 | 18 | 4 |
| 3 | `TrustPack.SB.Dungeons` | 48 | 296 | 41 | 36 | 0 | 15 | 3 |
| 4 | `TrustPack.ShB.Dungeons` | 43 | 258 | 42 | 34 | 0 | 13 | 6 |
| 5 | `TrustPack.EW.Dungeons` | 49 | 308 | 43 | 30 | 0 | 13 | 6 |
| 6 | `TrustPack.DT.Dungeons` | 51 | 303 | 59 | 37 | 0 | 13 | 10 |
| 7 | `TrustPack.Ultimates` | 8 | 462 | 165 | 0 | 8 | 0 | 0 |
| 8 | `TrustPack.Raids.ARR_SB` | 94 | 998 | 161 | 73 | 0 | 0 | 0 |
| 9 | `TrustPack.Raids.ShB_EW` | 75 | 932 | 223 | 69 | 1 | 0 | 0 |
| 10 | `TrustPack.Raids.DT` | 48 | 899 | 204 | 41 | 1 | 0 | 0 |
| 11 | `TrustPack.Trials.ARR_SB` | 58 | 794 | 154 | 54 | 5 | 0 | 0 |
| 12 | `TrustPack.Trials.ShB_DT` | 56 | 1133 | 192 | 54 | 7 | 0 | 0 |
| 13 | `TrustPack.DeepDungeons` | 91 | 871 | 396 | 74 | 0 | 0 | 0 |
| 14 | `TrustPack.Special` | 573 | 3965 | 570 | 345 | 3 | 0 | 0 |

## 四、8 大绝境战精修与跨阶段依赖清单（`TrustPack.Ultimates`）

| 模块 | TerritoryId | CFC GroupID | PrimaryDataId | 阶段数 | 标准组件 | 自定义骨架 | 跨阶段状态 | 精修状态 |
|---|---:|---:|---:|---:|---:|---:|---|---|
| `DMUModule` | 1094 | 1094 | `0x4C30` | 5 | 80 | 20 | 是（KeepOnPhaseChange / Blackboard） | 已精修（10Hz/150ms 仿真通过） |
| `FRUModule` | 1238 | 1006 | `0x459B` | 5 | 91 | 32 | 是（KeepOnPhaseChange / Blackboard） | 已精修（10Hz/150ms 仿真通过） |
| `DSW1Module` | 968 | 788 | `0x3139` | 2 | 12 | 3 | 是（KeepOnPhaseChange / Blackboard） | 已精修（10Hz/150ms 仿真通过） |
| `DSW2Module` | 968 | 788 | `0x313C` | 6 | 66 | 23 | 是（KeepOnPhaseChange / Blackboard） | 已精修（10Hz/150ms 仿真通过） |
| `TOPModule` | 1122 | 908 | `0x3D5C` | 6 | 48 | 20 | 是（KeepOnPhaseChange / Blackboard） | 已精修（10Hz/150ms 仿真通过） |
| `TEAModule` | 887 | 694 | `0x2C47` | 4 | 57 | 19 | 是（KeepOnPhaseChange / Blackboard） | 已精修（10Hz/150ms 仿真通过） |
| `UCOBModule` | 733 | 280 | `0x1FDF` | 5 | 57 | 19 | 是（KeepOnPhaseChange / Blackboard） | 已精修（10Hz/150ms 仿真通过） |
| `UWUModule` | 777 | 539 | `0x2212` | 5 | 51 | 29 | 是（KeepOnPhaseChange / Blackboard） | 已精修（10Hz/150ms 仿真通过） |

## 五、103 个四人本流式 C# 流程覆盖明细

| 资料片 | 流程类 | DutyKey | TerritoryId | CFC | 等级 | Boss 数 | 旧配置融合 | 区域解谜 |
|---|---|---|---:|---:|---|---:|---|---|
| RealmReborn | `D01SastashaFlow` | `d01sastasha` | 1036 | 4 | 15–18 | 4 | 已融合 | 已内嵌 |
| RealmReborn | `D02TamTaraDeepcroftFlow` | `d02tam_tara_deepcroft` | 1037 | 2 | 16–19 | 2 | 纯新流程 | - |
| RealmReborn | `D03CopperbellFlow` | `d03copperbell` | 1038 | 3 | 17–20 | 3 | 已融合 | - |
| RealmReborn | `D04HalataliFlow` | `d04halatali` | 1245 | 7 | 20–23 | 3 | 纯新流程 | - |
| RealmReborn | `D05TotorakFlow` | `d05totorak` | 1039 | 1 | 24–27 | 1 | 已融合 | - |
| RealmReborn | `D06HaukkeFlow` | `d06haukke` | 1040 | 6 | 28–31 | 3 | 已融合 | - |
| RealmReborn | `D07BrayfloxFlow` | `d07brayflox` | 1041 | 8 | 32–34 | 4 | 已融合 | - |
| RealmReborn | `D08QarnFlow` | `d08qarn` | 163 | 9 | 35–37 | 3 | 纯新流程 | - |
| RealmReborn | `D09CuttersCryFlow` | `d09cutters_cry` | 170 | 12 | 38–40 | 3 | 纯新流程 | - |
| RealmReborn | `D10StoneVigilFlow` | `d10stone_vigil` | 1042 | 11 | 41–43 | 3 | 已融合 | - |
| RealmReborn | `D11DzemaelDarkholdFlow` | `d11dzemael_darkhold` | 171 | 13 | 44–46 | 3 | 纯新流程 | - |
| RealmReborn | `D12AurumValeFlow` | `d12aurum_vale` | 172 | 5 | 47–49 | 3 | 纯新流程 | - |
| RealmReborn | `D13CastrumMeridianumFlow` | `d13castrum_meridianum` | 1043 | 15 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D14PraetoriumFlow` | `d14praetorium` | 1044 | 16 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D15WanderersPalaceFlow` | `d15wanderers_palace` | 159 | 10 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D16AmdaporFlow` | `d16amdapor` | 167 | 14 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D17PharosSiriusFlow` | `d17pharos_sirius` | 160 | 17 | 50–50 | 4 | 纯新流程 | - |
| RealmReborn | `D18CopperbellMinesHardFlow` | `d18copperbell_mines_hard` | 349 | 18 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D19HaukkeManorHardFlow` | `d19haukke_manor_hard` | 350 | 19 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D20LostCityOfAmdaporFlow` | `d20lost_city_of_amdapor` | 363 | 22 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D21HalataliHardFlow` | `d21halatali_hard` | 360 | 21 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D22BrayfloxsLongstopHardFlow` | `d22brayfloxs_longstop_hard` | 362 | 20 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D23HullbreakerIsleFlow` | `d23hullbreaker_isle` | 361 | 23 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D24TamTaraDeepcroftHardFlow` | `d24tam_tara_deepcroft_hard` | 373 | 24 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D25StoneVigilHardFlow` | `d25stone_vigil_hard` | 365 | 25 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D26SnowcloakFlow` | `d26snowcloak` | 1062 | 27 | 50–50 | 4 | 纯新流程 | - |
| RealmReborn | `D27SastashaHardFlow` | `d27sastasha_hard` | 387 | 28 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D28SunkenTempleOfQarnHardFlow` | `d28sunken_temple_of_qarn_hard` | 367 | 26 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D29KeeperOfTheLakeFlow` | `d29keeper_of_the_lake` | 1063 | 32 | 50–50 | 3 | 已融合 | - |
| RealmReborn | `D30WanderersPalaceHardFlow` | `d30wanderers_palace_hard` | 188 | 30 | 50–50 | 3 | 纯新流程 | - |
| RealmReborn | `D31AmdaporKeepHardFlow` | `d31amdapor_keep_hard` | 189 | 29 | 50–50 | 3 | 纯新流程 | - |
| Dawntrail | `D01IhuykatumuFlow` | `d01ihuykatumu` | 1167 | 826 | 91–92 | 3 | 已融合 | - |
| Dawntrail | `D02WorqorZormorFlow` | `d02worqor_zormor` | 1193 | 824 | 93–94 | 3 | 已融合 | - |
| Dawntrail | `D03SkydeepCenoteFlow` | `d03skydeep_cenote` | 1194 | 829 | 95–96 | 3 | 已融合 | - |
| Dawntrail | `D04VanguardFlow` | `d04vanguard` | 1198 | 831 | 97–98 | 7 | 已融合 | - |
| Dawntrail | `D05OrigenicsFlow` | `d05origenics` | 1208 | 825 | 99–100 | 4 | 已融合 | - |
| Dawntrail | `D06AlexandriaFlow` | `d06alexandria` | 1199 | 827 | 100–100 | 3 | 已融合 | - |
| Dawntrail | `D07TenderValleyFlow` | `d07tender_valley` | 1203 | 834 | 100–100 | 4 | 纯新流程 | - |
| Dawntrail | `D08StrayboroughDeadwalkFlow` | `d08strayborough_deadwalk` | 1204 | 981 | 100–100 | 3 | 纯新流程 | - |
| Dawntrail | `D09YuweyawataFieldStationFlow` | `d09yuweyawata_field_station` | 1242 | 1008 | 100–100 | 9 | 已融合 | - |
| Dawntrail | `D10UnderkeepFlow` | `d10underkeep` | 1266 | 1027 | 100–100 | 3 | 已融合 | - |
| Dawntrail | `D11MesoTerminalFlow` | `d11meso_terminal` | 1292 | 1028 | 100–100 | 3 | 已融合 | - |
| Dawntrail | `D12MistwakeFlow` | `d12mistwake` | 1314 | 1064 | 100–100 | 3 | 已融合 | - |
| Dawntrail | `D13TheClyteumFlow` | `d13the_clyteum` | 1330 | 1011 | 100–100 | 3 | 纯新流程 | - |
| Endwalker | `D01TowerOfZotFlow` | `d01tower_of_zot` | 952 | 783 | 81–82 | 3 | 已融合 | - |
| Endwalker | `D02TowerOfBabilFlow` | `d02tower_of_babil` | 969 | 785 | 83–84 | 3 | 已融合 | - |
| Endwalker | `D03VanaspatiFlow` | `d03vanaspati` | 970 | 789 | 85–86 | 3 | 纯新流程 | - |
| Endwalker | `D04KtisisHyperboreiaFlow` | `d04ktisis_hyperboreia` | 974 | 787 | 87–88 | 3 | 已融合 | - |
| Endwalker | `D05AitiascopeFlow` | `d05aitiascope` | 978 | 786 | 89–90 | 3 | 已融合 | - |
| Endwalker | `D06DeadEndsFlow` | `d06dead_ends` | 973 | 792 | 90–90 | 3 | 已融合 | - |
| Endwalker | `D07SmiletonFlow` | `d07smileton` | 976 | 794 | 90–90 | 3 | 纯新流程 | - |
| Endwalker | `D08StigmaFlow` | `d08stigma` | 986 | 784 | 90–90 | 3 | 纯新流程 | - |
| Endwalker | `D09AlzadaalsLegacyFlow` | `d09alzadaals_legacy` | 1050 | 844 | 90–90 | 3 | 纯新流程 | - |
| Endwalker | `D10FellCourtOfTroiaFlow` | `d10fell_court_of_troia` | 1070 | 869 | 90–90 | 7 | 纯新流程 | - |
| Endwalker | `D11LapisManalisFlow` | `d11lapis_manalis` | 1097 | 896 | 90–90 | 4 | 纯新流程 | - |
| Endwalker | `D12AetherfontFlow` | `d12aetherfont` | 1126 | 822 | 90–90 | 8 | 纯新流程 | - |
| Endwalker | `D13LunarSubterraneFlow` | `d13lunar_subterrane` | 1164 | 823 | 90–90 | 3 | 已融合 | - |
| Heavensward | `D01DuskVigilFlow` | `d01dusk_vigil` | 434 | 36 | 51–52 | 3 | 纯新流程 | - |
| Heavensward | `D02SohmAlFlow` | `d02sohm_al` | 1064 | 37 | 53–54 | 3 | 已融合 | - |
| Heavensward | `D03AeryFlow` | `d03aery` | 1065 | 39 | 55–56 | 3 | 已融合 | - |
| Heavensward | `D04TheVaultFlow` | `d04the_vault` | 1066 | 34 | 57–58 | 3 | 已融合 | - |
| Heavensward | `D05GreatGubalLibraryFlow` | `d05great_gubal_library` | 1109 | 31 | 59–60 | 3 | 已融合 | - |
| Heavensward | `D06AetherochemicalResearchFacilityFlow` | `d06aetherochemical_research_facility` | 1110 | 38 | 60–60 | 11 | 纯新流程 | - |
| Heavensward | `D07NeverreapFlow` | `d07neverreap` | 420 | 33 | 60–60 | 3 | 纯新流程 | - |
| Heavensward | `D08FractalContinuumFlow` | `d08fractal_continuum` | 430 | 35 | 60–60 | 9 | 纯新流程 | - |
| Heavensward | `D09SaintMociannesArboretumFlow` | `d09saint_mociannes_arboretum` | 511 | 41 | 60–60 | 6 | 纯新流程 | - |
| Heavensward | `D10PharosSiriusHardFlow` | `d10pharos_sirius_hard` | 510 | 40 | 60–60 | 3 | 纯新流程 | - |
| Heavensward | `D11AntitowerFlow` | `d11antitower` | 1111 | 141 | 60–60 | 3 | 纯新流程 | - |
| Heavensward | `D12LostCityOfAmdaporHardFlow` | `d12lost_city_of_amdapor_hard` | 519 | 140 | 60–60 | 3 | 纯新流程 | - |
| Heavensward | `D13SohrKhaiFlow` | `d13sohr_khai` | 1112 | 171 | 60–60 | 6 | 纯新流程 | - |
| Heavensward | `D14HullbreakerIsleHardFlow` | `d14hullbreaker_isle_hard` | 557 | 172 | 60–60 | 3 | 纯新流程 | - |
| Heavensward | `D15XelphatolFlow` | `d15xelphatol` | 1113 | 182 | 60–60 | 7 | 纯新流程 | - |
| Heavensward | `D16GreatGubalLibraryHardFlow` | `d16great_gubal_library_hard` | 578 | 196 | 60–60 | 3 | 纯新流程 | - |
| Heavensward | `D17BaelsarsWallFlow` | `d17baelsars_wall` | 1114 | 219 | 60–60 | 3 | 纯新流程 | - |
| Heavensward | `D18SohmAlHardFlow` | `d18sohm_al_hard` | 615 | 221 | 60–60 | 3 | 纯新流程 | - |
| Stormblood | `D01SirensongSeaFlow` | `d01sirensong_sea` | 1142 | 238 | 61–62 | 3 | 已融合 | - |
| Stormblood | `D02ShisuiOfTheVioletTidesFlow` | `d02shisui_of_the_violet_tides` | 616 | 235 | 63–64 | 3 | 纯新流程 | - |
| Stormblood | `D03BardamsMettleFlow` | `d03bardams_mettle` | 1143 | 240 | 65–66 | 3 | 纯新流程 | - |
| Stormblood | `D04DomaCastleFlow` | `d04doma_castle` | 1144 | 241 | 67–68 | 3 | 已融合 | - |
| Stormblood | `D05CastrumAbaniaFlow` | `d05castrum_abania` | 1145 | 242 | 69–70 | 3 | 已融合 | - |
| Stormblood | `D06AlaMhigoFlow` | `d06ala_mhigo` | 1146 | 247 | 70–70 | 3 | 纯新流程 | - |
| Stormblood | `D07KuganeCastleFlow` | `d07kugane_castle` | 662 | 262 | 70–70 | 3 | 纯新流程 | - |
| Stormblood | `D08TempleOfTheFistFlow` | `d08temple_of_the_fist` | 663 | 236 | 70–70 | 3 | 纯新流程 | - |
| Stormblood | `D09DrownedCityOfSkallaFlow` | `d09drowned_city_of_skalla` | 1172 | 279 | 70–70 | 3 | 纯新流程 | - |
| Stormblood | `D10HellsLidFlow` | `d10hells_lid` | 742 | 284 | 70–70 | 3 | 纯新流程 | - |
| Stormblood | `D11FractalContinuumHardFlow` | `d11fractal_continuum_hard` | 743 | 285 | 70–70 | 3 | 纯新流程 | - |
| Stormblood | `D12SwallowsCompassFlow` | `d12swallows_compass` | 768 | 536 | 70–70 | 4 | 纯新流程 | - |
| Stormblood | `D13BurnFlow` | `d13burn` | 1173 | 585 | 70–70 | 3 | 纯新流程 | - |
| Stormblood | `D14SaintMociannesArboretumHardFlow` | `d14saint_mociannes_arboretum_hard` | 788 | 584 | 70–70 | 3 | 纯新流程 | - |
| Stormblood | `D15GhimlytDarkFlow` | `d15ghimlyt_dark` | 1174 | 611 | 70–70 | 5 | 纯新流程 | - |
| Shadowbringers | `D01HolminsterFlow` | `d01holminster` | 837 | 676 | 71–72 | 3 | 已融合 | - |
| Shadowbringers | `D02DohnMhegFlow` | `d02dohn_mheg` | 821 | 649 | 73–74 | 3 | 已融合 | - |
| Shadowbringers | `D03QitanaRavelFlow` | `d03qitana_ravel` | 823 | 651 | 75–76 | 4 | 已融合 | - |
| Shadowbringers | `D04MalikahsWellFlow` | `d04malikahs_well` | 836 | 656 | 77–78 | 3 | 已融合 | - |
| Shadowbringers | `D05MtGulgFlow` | `d05mt_gulg` | 822 | 659 | 79–80 | 6 | 已融合 | - |
| Shadowbringers | `D06AmaurotFlow` | `d06amaurot` | 838 | 652 | 80–80 | 3 | 纯新流程 | - |
| Shadowbringers | `D07TwinningFlow` | `d07twinning` | 840 | 655 | 80–80 | 3 | 纯新流程 | - |
| Shadowbringers | `D08AkadaemiaAnyderFlow` | `d08akadaemia_anyder` | 841 | 661 | 80–80 | 3 | 纯新流程 | - |
| Shadowbringers | `D09GrandCosmosFlow` | `d09grand_cosmos` | 884 | 692 | 80–80 | 3 | 纯新流程 | - |
| Shadowbringers | `D10AnamnesisAnyderFlow` | `d10anamnesis_anyder` | 898 | 714 | 80–80 | 3 | 纯新流程 | - |
| Shadowbringers | `D11HeroesGauntletFlow` | `d11heroes_gauntlet` | 916 | 737 | 80–80 | 3 | 纯新流程 | - |
| Shadowbringers | `D12MatoyasRelictFlow` | `d12matoyas_relict` | 933 | 746 | 80–80 | 3 | 已融合 | - |
| Shadowbringers | `D13PaglthanFlow` | `d13paglthan` | 938 | 777 | 80–80 | 3 | 纯新流程 | - |
