# ESCAPE FROM WORK

办公题材第一人称搜打撤（extraction shooter，PvPvE）。一栋程序化的企业巨构（楼层号取真实随机号，**不设楼层总数**；一局固定 4 层）：进楼 → 搜刮 → 交战 → 撤离。

- 引擎：团结引擎 1.11.1（基座 Unity 2022.3.62t18）+ URP 14.2.0-t1
- 平台：Windows PC（单机优先，联机预留）
- 当前阶段：**战略转轨固定黄金地图切片（2026-12-03）**——纯程序化生成器（`LevelGen/` 与 `13-structure-first-spec.md`）已冻结归档，转向「百层巨构世界观 = 4–5 套黄金 4 层母版 × 局内变体」（详见 [15-gold-map-pivot.md](docs/3d-rebuild/15-gold-map-pivot.md)）；首套 4 层可玩切片 `GoldMap01.unity`（25F–28F，真实双跑楼梯 + 挑空中庭 + 玻璃隔断 + T4 四层战术地图 HUD）已接入纯 C# `Rules` 与 `RaidSession`，下一步推进 M2 战斗与 M3 搜打撤容器/背包/结算。

## 仓库结构

```
game/                        团结引擎工程（唯一工程，必须用 1.11.1 打开）
  Assets/_Project/Scripts/   Core / Data / LevelGen / Rules / Gameplay / AI / UI
  Assets/_Project/Scenes/    Whitebox（M0 白盒）、FloorTest（单层生成）、FloorStreamingTest、TowerTest（四层叠放）
  Assets/_Project/Materials/ 灰盒与程序化材质
  Assets/tests/              EditMode（含 Rules/） / PlayMode
docs/3d-rebuild/             00–14 设计与交接文档、screenshots/ 出图、tools/ 出图脚本
docs/research/               一手调研（撤离点 / 室内空间 / 数值经济）
docs/archive/                过期参考资料（AI 3D 生成，已被 10 取代）
```

旧 2.5D 原型（2026-07）已与当前工程完全隔离：只存在于分支 `legacy-2.5d`（指向 2026-07-17 的最后一次提交），`main` 只保留 2026-11-24 起重做的新工程，不含任何旧工程文件。

## 打开与运行

1. 用团结引擎 **1.11.1** 打开 `game/`（不要用别的版本，会静默改写 ProjectVersion）。
2. **黄金 1 号图（主推可玩切片）**：打开 `Assets/_Project/Scenes/GoldMap01.unity`（可用菜单 `Escape From Work/GoldMap/Build GoldMap01 Scene` 重建）→ Play。走真实双跑楼梯跨 4 层（25F–28F），站进中央电梯按 **E / Q** 上下切层；按 **M** 开 T4 四层战术迷雾地图（数字 `1–4` 或点左侧楼层条切层）；站在闸台旁按 **E** 拉闸、站进撤离点自动读条；调试键 **K** 对自己打 35 点伤害、**H** 用自救针、**G** 拉本端闸、**R** 重开一局。
3. 白盒：打开 `Assets/_Project/Scenes/Whitebox.unity` → Play → F3 看帧率。
4. 旧程序化沙盒（已冻结归档）：`FloorTest.unity`（菜单 `Escape From Work/M1/Build 3D Floor Scene`）与 `TowerTest.unity`（`TowerRuntime` 四层生成）。

## 测试

```powershell
$exe = "F:\Workspace\UNITY\2022.3.62t18\Editor\Tuanjie.exe"   # 按本机安装位置替换
$args = '-batchmode -projectPath "F:\Workspace\ESCAPE FROM WORK\game" -runTests -testPlatform EditMode -testResults "<repo>\game\TestResults\editmode.xml" -logFile "<repo>\editmode.log"'
Start-Process -FilePath $exe -ArgumentList $args -Wait
```

`Start-Process -ArgumentList @(...)` 会把含空格的路径拆开（报 `Couldn't set project path to: ...F:/Workspace/ESCAPE`），所以上面把整条参数拼成一个带引号的字符串。
注意：`-runTests` **不能带 `-quit`**（会 exit 0 但不生成 XML）；同一工程同时只允许一个编辑器实例；测试完等 `Tuanjie` 进程退出、`game\Temp\TuanjieLockfile` 消失再读 XML；batchmode 启动可能被 licensing 卡 5–6 分钟（日志冻结但 CPU 在跑，属正常）。
当前基线：**EditMode 553 条、PlayMode 4 条，全绿**（2026-11-29 实测；改生成器任何规则前先跑一遍当基线）。

## 代码地图（`game/Assets/_Project/Scripts/`）

- `LevelGen/`：生成器。`SlicePlanner`（固定 4 层、真实楼层号）、`FloorGenerator` / `FloorEnvelope`、区域与形状（`ZonePartition` / `ZoneConnect` / `ZoneFill` / `PolyGeom` / `ZonePlanBuilder`）、走廊与门（`CorridorSlicer` / `CorridorBreaks` / `RoomDoorPolicy` / `PolyDoorPolicy`）、设施语法（`FacilityGrammar` / `GrammarLibrary`）、竖向与撤离（`StairGraphPlan` / `ExtractionPlan`）、实体化（`FloorGeometry` / `PolyWallBuilder` / `FloorChunk*`）、审计（`LevelAudit` / `SightlineAudit` / `FloorValidator`）。
- `Rules/`：**纯 C# 规则层**（`noEngineReferences`，不引用 UnityEngine）：`DamageModel` / `DamageTuning`、`Ballistics`、`VitalsModel`、`ItemDb` / `GridInventory`、`LootTuning` / `LootRoller`、`RunState`（对局时钟、阶段、撤离可用性/可见性、读条、拉闸、电梯卡、倒地/救援/灭队）。
- `Gameplay/`：`TowerRuntime`（四层运行时 + E/Q 切层）、`Raid/RaidSession` + `ExtractionChannel` + `GateSwitch`（对局接线）、`Player/FirstPersonController` + `PlayerVitals`、`Weapons/HitscanWeapon` + `ImpactFx`。
- `UI/`：`MapHud`（雾图，旧规则待 T4）、`RaidHud`（时钟/阶段/生命/护甲/读条/事件/结局覆盖）、`PlayTestControls`。
- `Editor/`：场景与出图（`M1FloorScene`、`TowerSetup`、`TowerCapture`、`SurveyCapture`、`ZoneAxonRender`）、`FloorLabWindow`、材质与道具管线（`MaterialArtLibrary`、`PropPipeline`）、探针（`WallGapProbe` / `RoomGapProbe` / `DeadSpaceProbe` / `PropAuditProbe`）。

## 开发约定

- 只用团结引擎 **1.11.1** 打开 `game/`；同一工程同时只允许一个编辑器实例。
- 生成器必须确定性：同一 seed 结果完全一致，禁止 `UnityEngine.Random`（统一用 `System.Random` 实例）。
- asmdef 单向分层：`Core` ← `Data` ← `LevelGen` / `Rules` ← `Gameplay` / `UI`；`Rules` 不依赖上层、也不引用 UnityEngine（为联机与无头测试预留）。
- `-runTests` 不能带 `-quit`；改完 `.cs` 要 touch（编辑器会跑旧 DLL）。
- 设计文档只写进 `docs/3d-rebuild/`；中文 Markdown 用编辑器改，不要用 PowerShell 整篇改写。
- 团结打开工程会改写 `URP-HighFidelity-Renderer.asset` / `ShaderGraphSettings.asset` / 部分 `.mat` 的行尾，提交前 `git checkout --` 还原。
- 未经明确指示不要 commit / push。
- 接手先读 [07-handoff.md](docs/3d-rebuild/07-handoff.md) → [11-todo-handover.md](docs/3d-rebuild/11-todo-handover.md) → 13/14（在做的两条工作线）。

## 设计文档

| 文档 | 内容 |
|---|---|
| [00-decisions.md](docs/3d-rebuild/00-decisions.md) | 已定决策（FPS、PvPvE、逐层匹配、存档点、Boss、地图迷雾…） |
| [01-tech-plan.md](docs/3d-rebuild/01-tech-plan.md) | 技术方案（工程、包、asmdef、生成管线预算、存档、联机） |
| [02-level-design.md](docs/3d-rebuild/02-level-design.md) | 关卡设计（尺度、层高吊顶、走廊分级与掩体、出生撤离、地图迷雾） |
| [03-milestones.md](docs/3d-rebuild/03-milestones.md) | 里程碑定义、验收门槛、风险与不做清单（当前状态见 07/11） |
| [04-3d-assets.md](docs/3d-rebuild/04-3d-assets.md) | 3D 资产命名与建模规范 |
| [05-plan-prototype.md](docs/3d-rebuild/05-plan-prototype.md) | 2D 平面原型（Python）与结论 |
| [06-raid-structure.md](docs/3d-rebuild/06-raid-structure.md) | 对局结构：固定 4 层、30 分钟、撤离与封死区、29 项拍板 |
| [07-handoff.md](docs/3d-rebuild/07-handoff.md) | **交接文档：现状 / 代码地图 / 已完成 / 下一步 / 教训 / 资源清单** |
| [08-materials.md](docs/3d-rebuild/08-materials.md) | PBR 材质库 31 套（清单 / tiling / 槽位 / 生成方式） |
| [09-facilities.md](docs/3d-rebuild/09-facilities.md) | 设施语法库 12 类 × 主题包与验收 |
| [10-art-pipeline.md](docs/3d-rebuild/10-art-pipeline.md) | 美术管线：Blender 82 道具 / 图生 3D / Unity 导入 |
| [11-todo-handover.md](docs/3d-rebuild/11-todo-handover.md) | 待办总表、拍板记录、环境坑、分批记录 |
| [13-structure-first-spec.md](docs/3d-rebuild/13-structure-first-spec.md) | 生成器骨架重构（区域先行 / 非轴对齐）规格与验收（2026-12-03 已冻结） |
| [14-rules-and-run-state.md](docs/3d-rebuild/14-rules-and-run-state.md) | 规则层与对局规则工作包（Rules / RunState / RaidSession） |
| [15-gold-map-pivot.md](docs/3d-rebuild/15-gold-map-pivot.md) | **战略转轨与「黄金 1 号图（GoldMap01）」规格**（2026-12-03 拍板执行） |
| [docs/archive/](docs/archive/ai-3d-generation-reference.md) | 归档：AI 3D 在线服务与 MCP 方案参考（已被 10 取代） |
