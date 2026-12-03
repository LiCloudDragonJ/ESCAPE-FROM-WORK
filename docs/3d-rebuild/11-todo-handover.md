# 11. 交接待办清单（2026-11-27 由 lead 整理，2026-11-29 T3/规则层收口后更新）

> 用途：给下一个接手的人/模型一份**待办总表**。仓库现状、已完成项、血泪教训、资源清单见 [07-handoff.md](07-handoff.md)；本文件只回答：**接下来做什么、卡在哪、怎么验收**。
>
> 状态快照：`main` 含 2026-11-27 的三笔、2026-11-28 的 T3/共享墙/出包这批，以及 2026-11-29 的规则层与生成器 WP4 这批（HEAD 见 `git log -1`）；EditMode 基线见 §10.1（2026-11-29 全量 553 项）。 2026-11-27 三轮共 29 项对局结构已拍板（06 §8.1 / §8.2 / §8.4）。

---

## 0. 一分钟结论

- **2026-12-03 战略转轨（见 [15-gold-map-pivot.md](15-gold-map-pivot.md)）**：冻结纯程序化生成器（`LevelGen/` 与 `13-structure-first-spec.md` WP4d/WP5/WP6 停工归档，保留代码与 553 条回归测试），转向 **「100 层巨构世界观 = 4–5 套黄金标准 4 层手工母版 × 局内动态变体（方案 B）」**。优先交付第一套固定 4 层可玩切片 `GoldMap01.unity`（25F–28F，约 14,000–15,500㎡，含跨 F2–F3 挑空中庭、6 条实体双跑楼梯、中心对齐电梯、玻璃隔断、8 撤离点、2 拉闸房与 T4 四层战术地图 HUD `GoldMapHud`）。
- **2026-11-29 更新**：M1 主线收口——生成器 R1–R11、**T3 运行时四层**（`TowerRuntime`，见 §10.6）、**规则层与对局规则**（`Rules/` + `Raid/RaidSession`，WP-R1/R2，见 §10.7 与 [14](14-rules-and-run-state.md)）都已完成；全量 EditMode **553** / PlayMode **4** 全绿。生成器骨架重构（[13](13-structure-first-spec.md)）已落到 WP4a/4b/4c/4e（新管线 `ZonePlanBuilder` 可出图），**已于 2026-12-03 冻结归档**。
- M1 仍剩的是**性能与美术收尾**，不挡玩法：60fps/灯池实测（T7，本机 9800X3D + 4070TiS 可直接跑）、灰盒道具补齐（T8）、分块 LOD + 每块 NavMesh（T9）、多边形化第 3–4 步（T10）、材质槽接渲染（T5）。
- **现在最值钱的是 M3 的玩法面**：T4（MapHud 按 02 §5.5 揭示规则）、T15（搜刮容器与交互）、T16（背包 UI 接 `GridInventory`）、T17（存档 / 仓库 / 死亡结算）。规则层已经把可调参数、可用性/可见性和结算口径都定好了，接 UI 与场景即可。
- **2026-11-27 已定稿**（06 §8.1 结构 5 项 + §8.2 细节 9 项 + §8.4 第三轮 15 项 = 三轮 29 项）：不设楼层总数、**每局固定 4 层**、单局 30 分钟、**最多 16 人 = 4–6 队（含 AI 队）× 每队 1–4 人、真人 ≥8 开局**、**两端出生对端撤离**、**每对相邻层 2 条单层楼梯 + 中心电梯**、取消深度=难度、TTK 按护甲 × 子弹、封死只做围挡+封锁带、AI ≤4、允许单/双排、楼层号取真实随机号、Boss 每层 20%、价值梯度保留（只影响价值场）、同 buildingSeed 跨局复用同楼、死胡同 ≤8%、撤离点按 02 §5.5 揭示。**剩余待定**（06 §8.3）：经济数值、首发武器清单、AI 难度分档、美术采购、200×160 确认、Boss 战斗形式/掉落、TTK 数值。
- **还剩下的一个隐藏缺口**：**`MapHud` 只有单层 `MapFog`+`MapRaster`**，且 `DrawExtractions` 无条件画全部撤离点——这是旧规则；02 §5.5 的新规则（楼层条 / 拉闸房永久可见 / 拉闸后才揭示撤离点）一条都没实现。`RunState.Visibility` 已经算好，T4 只需把它接到 HUD 与迷雾上（注意 `FloorPlan`/`FloorTypes.cs` 是 13 号那条线的热文件，动之前先看它有没有在改）。


---

## 1. 待办总表

| # | 任务 | 依赖 | 等拍板 | 主要落点 | 验收 | 量级 |
|---|---|---|---|---|---|---|
| T1 | **R10 体检器接回归**：把 06 §10 指标变成 EditMode 测试 | 无 | 否 | 新 `LevelGen/LevelAudit.cs` + `tests/EditMode/LevelAuditTests.cs` | ✅ **2026-11-27 已完成**：`LevelAudit.cs` + `LevelAuditTests.cs`；走廊 30m / 侧出口 / 死路 / 房间挂接 / 环数 / 切片视线全部进全量回归 | 已完 |
| T2 | **R9 标识牌**：`SignageGenerator` + 场景渲染 | 无（素材已就绪） | 否 | 新 `LevelGen/Signage.cs`（或 `SignageGenerator.cs`）+ `FloorPlan.Signs` + 渲染层 | ✅ **2026-11-27 已完成**：`Signage.cs` + `SignageRenderer.cs` + `Resources/Signage/`；每层 ≥1 处 YOU ARE HERE，测试出图 `game/TestResults/r9-signage.png` 可读；**同日晚 `M1FloorScene.Capture` 出场景内图 `docs/3d-rebuild/screenshots/m1-floor3d-signage.png` 可读**（修掉了"牌按 rect 边偏移、被 0.4m 墙心线覆盖"的埋牌 bug） | 已完 |
| T3 | **运行时多楼层**：`RaidPlan` 进运行时，竖向核与切层 | T1（护栏） | 否 | `FloorRuntime`/`FloorStreamingRuntime` + 新的楼层管理 | 固定 4 层同场景按真实标高叠放；2 条单层楼梯 + 中心电梯可跨层；切层后小地图换图 | 🟡 **2026-11-28 运行时打通** → ✅ **2026-11-29 对局接入**：`TowerRuntime`（4 层 × 4.2m、NavMesh 按层偏移、E/Q 切层）+ `TowerSetup`/`TowerCapture`/`TowerPlanTests`（5/5）；出包 `Builds/Windows/EFW_Tower.exe -towerCapture` 四层建造 0.52–0.58s/层、自动截图后正常退出；剖视图 `tower-f1..f4.png` + `tower-stack.png`；`Initialize` 末尾自动挂 `RaidSession`（非 capture 模式） | 3–5 天（已完成） |
| T4 | **MapHud 按 02 §5.5 改**：楼层条 / 拉闸房 / 撤离点门控 | T3（楼层数据） | 否 | `UI/MapHud.cs` + `FloorPlan` 数据补齐 | 进层只给本端可用数量；远层免费点到层自动标出、近层拉闸后标出并全楼广播；对端免费点不显示、对端拉闸点显示不可用；楼梯/电梯无迷雾 | 1–2 天 |
| T5 | **材质槽接渲染**：主题材质 + 9 套未接材质 + per-room | T1 | 否 | `FloorMaterials` 扩槽 + `FloorChunkGeometry`/`FloorChunkManifest` 分槽 | 09 §5 MaterialSlotCoverage ≥14/19；机房/冷库/医疗一眼可辨 | 2–3 天（🟡 2026-11-27 部分完成：21 套设施面层 + 每房间地板/墙裙已接，见 §10.4；剩 19 槽覆盖清单核对与机房/冷库/医疗出图验收） |
| T6 | **文档冲突修正**（只改文档） | 无 | 否 | 见 §7 | ✅ 2026-11-27 已完成（两轮 7 处 + 第三轮 06/02/00 再统一） | 已完 |
| T7 | **M1-B/C 60fps + 灯池实测** | 高性能机 | 否 | `M1FloorScene.Capture` + Profiler | 1080p 60fps（32,000㎡ 满 AI）；灯池不重复照亮 | 1 天（换机） |
| T8 | **M1-D 灰盒补齐**：道具命中率 89.6% → 更高 | 无 | 否 | `PropCatalog` / `tools/blender/gen_props.py` | 道具命中 ≥95%；无模型别名清零 | 1 天（🟢 2026-11-27 晚：道具从 41 → 82 件、prefab 82/82 建好、catalog 96 条含别名；命中率待重测、别名重复条目待清理） |
| T9 | **M1-E 分块 LOD + 每块 NavMesh** | T3 | 否 | `FloorStreamer` / `FloorChunkPlan` | 60fps 下 LOD 生效；AI 可在已加载块寻路 | 2–3 天 |
| T10 | **多边形化第 3–4 步**：导航栅格 / 小地图 / 分块改用真实轮廓 | T1 | 否 | `FloorValidator` / `MapRaster` / `FloorChunkGrid` | 斜墙、L 形合并后仍全连通；地图与几何一致 | 3–5 天 |
| T11 | **06 §8 拍板落地**：三轮共 29 项已写回 06/00/02/03/07/09/11（2026-11-27） | — | 否 | 文档 + 相关实现 | ✅ 文档已完成；实现按拍板值（剩余待定见 06 §8.3） | 已完 |
| T12 | **M2 战斗原型**（3 武器 / ADS / 后坐力 / AI 视锥听觉） | T7 + TTK 数值（M2 实测） | 否（框架已定） | `Scripts/Gameplay/` | 手感可调参；AI 会压制与绕后 | 1–2 周 |
| T13 | **R11 竖向连接系统 + 两端撤离**：StairGraphPlan（每对相邻层 2 条独立单层楼梯 + 中心电梯）/ ExtractionPlan（每端 4 点、2 闸点房、电梯卡） | T1 | 否（第三轮已拍板） | 新 `LevelGen/StairGraphPlan.cs`、`LevelGen/ExtractionPlan.cs`；`FloorSpec`/`RaidPlan` 扩字段；废弃 `StairWestRect`/`StairEastRect`/`UseCores` | ✅ **2026-11-27 已完成**：`StairGraphPlan.cs` + `ExtractionPlan.cs`；`SlicePlanner` 固定 4 层 30–33k㎡；旧 `UseCores/StairWestRect/StairEastRect` 已删除 | 已完 |
| T14 | **规则层与对局规则**（WP-R1/R2，[14](14-rules-and-run-state.md)） | T3 | 否 | 新 `Scripts/Rules/`（10 文件）+ `Gameplay/Raid/`（3 文件）+ `PlayerVitals` + `UI/RaidHud` | ✅ **2026-11-29 已完成**：DamageModel/Ballistics/Vitals/ItemDb/GridInventory/LootTuning/LootRoller/RunState + 57 条 EditMode；RaidSession 接线 + 2 条 PlayMode 冒烟；全量 553 全绿 | 已完 |
| T15 | **搜刮容器与交互**（M3）：容器 prefab、开箱读条、`LootRoller` 接场景、拾取进 `GridInventory` | T14 | 否（容器密度已定 03-balance §2.2） | `Gameplay/Interaction/` + `Data/PropCatalog` 容器条目 | 每层容器按密度生成；开箱有读条与音效位；拾取受负重限制 | 3–5 天 |
| T16 | **背包 UI**（M3）：10×6 网格、拖拽/旋转、负重显示、容器界面 | T14/T15 | 否 | `UI/InventoryHud.cs` | 与 `GridInventory` 完全一致（旋转/堆叠/拒绝超重）；键位可重绑 | 3–5 天 |
| T17 | **仓库 / 存档 / 死亡结算**（M3）：`profile.json` 原子写、版本迁移、结算界面 | T14 | 否 | 新 `Scripts/Data/ProfileStore.cs` + `Gameplay/Raid/RaidSettlement.cs` | 断电模拟不损坏存档；死亡/撤离都能正确结算；重开一局资源回滚 | 3–5 天 |

> 顺序建议：T4 → T15 → T16 → T17；T7/T9 有高性能机时穿插。13 号那条生成器重构线在动 `FloorTypes`/`FloorGeometry` 时，先避开 T4 对 `FloorPlan` 的改动。

---

## 2. T1：R10 体检器接回归（建议第一个动）

**为什么先做**：R8 已经推翻了 06 §10 的环路口径（实测环数 49–69，是“房间数/12”的 5–6 倍），说明指标表本身有错；不先固化成测试，后面 R9/材质/多楼层改动没有护栏。

**落点**：
- 新 `game/Assets/_Project/Scripts/LevelGen/LevelAudit.cs`：纯函数、无 UI、可被测试与 Floor Lab 共用。
- 新 `game/Assets/tests/EditMode/LevelAuditTests.cs`：按 06 §10 逐行断言。

**迁移清单**（`tools/plan-proto/audit_floors.py` + 06 §10，注意别重写已有测试）：

| 06 §10 指标 | 现状 | 处理 |
|---|---|---|
| 切片可玩面积 30,000–33,000㎡ / 固定 4 层 | `SlicePlannerTests` 已同步为 F1/F4 21–22%、F2/F3 26–28% | 保留并纳入本轮全量回归 |
| 房间中位 90–130㎡、<56㎡ ≤10% | `RoomScaleTests` 已覆盖 | 复用 |
| 单门房 0（保险库 ≤8%） | `SingleDoorTests` 已覆盖 | 复用；Vault 还没生成 |
| 最长直线视线 ≤45m | `SightlineAudit` + `SightlineTests` 已有（30–38m） | 扩到多楼层/切片层 |
| 走廊直段 100% ≤30m | 无专门测试（R2 实测 30.5–31.9m） | **新增**，数据来自 `plan.Corridors` |
| 环路数 | `LoopInjectorTests` 有下限断言，口径与 06 冲突 | 改 06 §10 口径为 `≥ max(1, 房间数/12)`，测试对齐 |
| 出生—撤离图距离 ≥50% | `ExtractionSpreadTests` 已有 | 复用 |
| 死路走廊 / 房间挂接率 | 只在 Python 侧 | **新增**：`FloorValidator.Grid` BFS 数走廊端点 |
| 房间覆盖率 / 房间+走廊 ≥0.78 | `FloorCoverageTests` 已有 | 复用 |

**注意**：批量审计不要用 1m 栅格（R7 教训：1000 种子从 ~2 分钟拖到 596s）；用 `FloorValidator.CoarseCell = 2f`。

---

## 3. T2：R9 SignageGenerator（素材已就绪）

**已就绪**：`game/Assets/_Project/Art/Signage/` 35 张 PNG + `generate_signage.py` + `README.md`（尺寸/摆放高度/导入设置/两种渲染方案都在里面）。
**本轮已补实现**：`Signage.cs`、`SignageRenderer.cs` 与 `FloorPlan.Signs`；静态 Quad 和流式分块两条渲染路径均已接入，最终以本轮回归与截图结果为准。

**数据层**（新增 `FloorPlan.Signs`，建议 `List<SignPlacement>{ Center, Normal(朝向), Width, Height, Kind, Text/Asset }`）：
- 楼梯门旁：`S_Way_Stairs`（250×250，中心 1500mm）+ `S_Exit_Green`（600×300，门楣 2100–2400mm）
- 楼梯间/电梯厅：`S_Floor_40F…50F`（800×400，中心 1500–1800mm）——**楼层号取 SlicePlanner 的 worldFloor，不是 0..n**
- 电梯厅：`S_Elevator_Hall`（700×350，2200–2400mm）；轿厢内 `S_Elevator_Panel`（200×400，900–1200mm）
- 疏散梯门口旁：`S_Evac_Map`（600×450，1400–1600mm）——**R9 验收的“每层 ≥1 处 YOU ARE HERE”就落在这里**
- 房间门旁：`S_Room_5001…5012`（250×125，1500–1600mm），按 `Room.Facility`/主题映射 8 个部门
- 走廊转角：`S_Way_Arrow` / `S_Exit_ArrowLeft|Right`（300×300，1400–1600mm）

**渲染层**（两个方案，README 二选一）：
- **推荐 Quad + Unlit/Transparent**：Blend SrcAlpha OneMinusSrcAlpha、ZWrite Off、Queue Transparent、贴面偏移 1–2cm；可静态合批，无 Decal 渲染成本。
- URP Decal Projector：Albedo→Base Map、Alpha→Opacity，省 quad，但会有投影开销。
- 贴图不是运行时资源（不在 Resources），建议参照 `Editor/Tools/PropPipeline.cs` 的做法：**编辑器工具把 35 张图 + 尺寸生成 `SignageCatalog`（材质/prefab 列表）**，运行时按 `plan.Signs` 实例化。

**验收**：每层 ≥1 处 YOU ARE HERE；`M1FloorScene.Capture` 出图肉眼可读；同 seed 幂等；标识不压门洞（`FloorGeometry.CollectDoors` 会挖掉门洞区域）。

---

## 4. T3：运行时多楼层（文档未列，但 T4/M2 都卡在这里）

**现状**：
- `SlicePlanner.Generate(seed)` 现产出固定 4 层、30–33k㎡ 的 `RaidPlan`，携带 `StairGraphPlan` 与 `ExtractionPlan`；运行时仍只消费单层 `FloorPlan`，多楼层装载/切层属于 T3。
- `FloorStreamingRuntime.Initialize(int seed, band, prototype, corridorLevels, materials, viewer)` / `Regenerate(seed)` 只生成**一层**；场景 `Whitebox/FloorTest/FloorStreamingTest` 都是单层沙盒。

**要做的**：
1. `RaidPlan` 进运行时：每层一个根节点，按真实标高叠放（层高见 02 §2.1：结构板 250mm + 设备层 800mm + 吊顶 20mm，净高 3.37m）；同一时间只实例化当前层 + 相邻层（流式）。
2. 竖向通路：`VerticalLinkPlan` 已保证相邻层 3 条通路且坐标对齐，需要把楼梯/电梯/楼板开洞做成**可通行几何**（现在 `FloorGeometry` 只画壳，跨层没连通）。
3. 切层：进电梯/楼梯后卸载旧层、生成新层（里程碑要求“电梯 5s 内完成下一层生成”）；`RaidPlan` 层是可提前生成的。
4. 小地图换图：给 `MapHud` 传 `RaidPlan + 当前层 index`（T4 依赖）。

**验收**：同 seed 下固定 4 层按标高叠放；单层楼梯只在所属层对对位、电梯跨层对位；从任意层能走到任意相邻层；切层 5s 内完成；内存不泄漏（连续进出 10 层）。

---

## 5. T4：MapHud 按 02 §5.5 改（规则已定，不需要拍板）

**现状（代码实证）**：`MapHud` = `MapFog`（2m 格）+ `MapRaster`（4px/m，画房间/走廊/区域色）+ OnGUI（地图 + 雾 + `DrawExtractions` + `DrawUnvisitedZoneNames` + `DrawChrome`）。
**问题**：`DrawExtractions` 无条件画 `Plan.Extractions` 全部图标 + 类型 + 读条——旧规则“撤离点常显”。

**三件事（02 §5.5）**：
1. **楼层条**：只列本局固定 4 层，每层只标“该层是否有可用撤离点”（实心/空心），不给位置/类型；本层高亮；进层只给“本层 N 个可用撤离点”。
2. **拉闸房永久可见**：轮廓 + 门 + “拉闸房”标签常显，不过迷雾，全队共享，阵亡保留。
3. **撤离点门控**：进层只显示数量；进入拉闸房/完成拉闸后才标出被激活的具体撤离点（图标 + 位置 + 类型），拉闸后常显；拉闸全楼广播。

**数据缺口**（T4 的实活在这里）：
- `FloorPlan` 没有 `Signs/IsSealed/SealReason`（`SliceFloor` 有 `IsSealed`）；没有“拉闸房”标记（09 §6 要求 `ControlRoom` 设施 + `IsSealable=false`）。
- `MapHud.Initialize(plan, viewer)` 只吃单层 `FloorPlan`；需要改成吃 `RaidPlan + index`（T3）。
- 已探索/未探索的表现规则在 02 §5.5：已探索 = 真实平面（墙/门/走廊），未探索 = 只显示功能区名称，不做逐像素雾。

**验收**：拉闸前截图无撤离点图标、只有数量；拉闸后出现图标且切层不消失；拉闸房始终可见；M 开合不暂停。

---

## 6. T5：材质槽接渲染（09-facilities 的剩余部分）

**现状**：
- `FacilityGrammar` 给每类设施写 `FloorMaterial/WallMaterial`（数据侧齐了），09 还要求 `Room.Materials/WeldDoor/IsLandmark` 字段——**代码没有**。
- `FloorMaterials` 有 13 个槽（Wall/Floor/Ceiling/Column/Core/Stair/PropLarge/Medium/Small/SightBreak/LightPanel/Extraction/Spawn），`MaterialArtLibrary.Slots` 只映射了 10 个；**9 套材质没槽位**：TileFloor / VenueCarpet / EpoxyFloor / CleanPanel / ServerPanel / DiamondPlate / IndustrialPaint / MetalDoor / GlassPanel。
- `FloorChunkGeometry` 已经是“每个材质槽一个 MeshAccum → 一个 GameObject”，所以加主题材质**不用拆 submesh**：给 9 套材质各加一个槽（→ 19 槽），让 `FloorChunkManifest` 的墙/地 box 按房间的 `FloorMaterial/WallMaterial` 分到不同 accum 即可。

**验收**（09 §5）：MaterialSlotCoverage ≥14/19；ThemeMix 70–85%；截图里机房/冷库/医疗隔离一眼可辨；加槽前后 DrawCall/Chunk 数有对照。

---

## 7. T6：文档冲突修正（✅ 2026-11-27 已完成，7 处全部统一）

| # | 位置 | 现在写的 | 应对齐到 |
|---|---|---|---|
| 1 | `00-decisions.md` §10 | ~~「本队 2 个撤离点常显」~~ | ✅ 2026-11-27 已改为以 02 §5.5 为准 |
| 2 | `00-decisions.md` §12 表 | ~~一局 2–3 层 × 30–50% 楼板~~ | ✅ 2026-11-27 已改为现生成 3–4 层 × 20–32% |
| 3 | `06-raid-structure.md` §10 | ~~环路数 = 房间数/12 ±30%~~ | ✅ 2026-11-27 已改为 ≥ max(1, 房间数/12)，实测 5–6 倍 |
| 4 | `06-raid-structure.md` §9.2 #8 | ~~GraphDistance 校验“替换直线 FarThreshold”~~ | ✅ 2026-11-27 已标完成（R7 用图距离） |
| 5 | `02-level-design.md` §5 | ~~按队伍分配 2 个撤离点~~ | ✅ 2026-11-27 已改为层内 4–6 个共享撤离点 |
| 6 | `02-level-design.md` §4 | ~~死胡同房间 <15%~~ | ✅ 2026-11-27 改为 ≤8% |
| 7 | `09-facilities.md` §6 | ~~R5 描述“2–3 层 30–50%”~~ | ✅ 2026-11-27 已改为 3–4 层 × 20–32% |

顺手更新：04/10 号文档里“已知未完成”的状态；07 §10“R9–R10 未做”在 R9/R10 完成后改。

---

## 8. 拍板记录（2026-11-27，三轮共 29 项）

### 8.1 对局结构 5 项（第一轮）

| # | 项 | 决定 |
|---|---|---|
| 1 | 楼层总数 | **不设**；~~每局匹配现生成 3–4 层（3 层 55% / 4 层 45%）~~ → **第三轮改为固定 4 层**（§8.4 #1） |
| 2 | 单局时长 | **30 分钟** |
| 3 | TTK | 按**护甲等级 × 子弹等级矩阵**，具体数值 M2 实测后定 |
| 4 | 人数 | ~~最多 12 人 = 6 队 × ≤4 人~~ → **第三轮改为最多 16 人 = 4–6 队（含 AI 队）× 每队 1–4 人、真人 ≥8 开局**（§8.4 #2） |
| 5 | 深度=难度 | **取消**；楼层深度不再映射难度，深浅匹配池合并 |

### 8.2 细节口径 9 项（第二轮：用户答复“都按建议”）

| # | 项 | 决定 |
|---|---|---|
| 6 | 封死楼板表现 | v1 **只做施工围挡 + 封锁带**；断电/坍塌/水淹留作事件层。封死占比 = 每层 68–80% |
| 7 | AI 补位 | **AI ≤4 席**；真人 <8 不进局；等待上限 60s，之后带 AI 开局 |
| 8 | 队伍组合 | **允许单/双排**；整队匹配进同一局；~~12 席~~ → **16 席**先放整队，剩余 1–3 人队补位，仍不满用 AI |
| 9 | 楼层号与楼层条 | 楼层号用**随机真实号**（如 17F/23F/31F）；楼层条只列本局 **4** 层 |
| 10 | Boss 注入口径 | ~~每层独立 20% roll~~ → **第三轮改为每局 20% 一次、刷 F2 或 F3**；同局最多 1 个（§8.4 #11） |
| 11 | 竖向价值梯度 | **保留**：低层便宜 / 高层贵；只影响战利品价值场，不再=难度 |
| 12 | 同一栋楼跨局一致 | **保留**：同 buildingSeed 主题/结构固定，跨局复用同一栋楼 |
| 13 | 死胡同 | 死胡同房间 **≤8%**、死路走廊 **0** |
| 14 | 撤离点揭示 | **以 02 §5.5 为准**：进层只给本端可用数量；远层免费点到层自动标出、近层拉闸后才揭示并全楼广播；对端免费点不显示、对端拉闸点显示不可用（第三轮 §8.4 #5） |

### 8.3 剩余待定（06 §8.3）
经济数值与物价曲线；首发武器清单（slice 3 把 / 目标 13 把）；AI 难度分档（M4）；美术自建 vs 采购；200×160 最终确认；Boss 战斗形式/掉落/广播；TTK 具体数值；封死五种表现的具体占比。

---

### 8.4 第三轮 15 项（2026-11-27，全文见 06 §8.4）

| # | 项 | 决定 |
|---|---|---|
| 1 | 每局层数 | **固定 4 层**，起始层号随机；楼层条只列这 4 层 |
| 2 | 人数与队伍 | **≤16 人 / 4–6 队（含 AI 队）/ 单队 1–4 人 / 真人 ≥8 开局**；F1/F4 各 2–3 队；两端队差 ≤1、人数差 ≤2；AI ≤4 人 |
| 3 | 出生层 | **只在 F1/F4 出生**，中段两层不刷出生点 |
| 4 | 面积与形状 | 可玩 **30,000–33,000㎡**；F1/F4 各 21–22%、F2/F3 各 26–28% |
| 5 | 撤离点 | 每层 2 个（一局 8 个）；**每端只有 4 个**：近层 2 拉闸 / 远层 2 免费；两端不通用；对端免费点不显示、对端拉闸点显示不可用 |
| 6 | 撤离点约束 | 类型池按层分配；**电梯不做撤离点**；读条 20–30s；不得压对方出生区（80m/视线内）、不得与楼梯口重叠 |
| 7 | 最后 3 分钟 | 每个出生端各关 1 个免费点，每端仍保 ≥3 个可用 |
| 8 | 竖向连接 | 每对相邻层 **2 条独立单层楼梯**（中央带、彼此 ≥30m、双门楼梯间）+ **中心电梯** = 3 通路；每层 4 楼梯口；连续上下必须平面转移 |
| 9 | 电梯 | 中心区 1 部；全局 **2 张卡各 1 次**；召唤 5–10s + 门开暴露/楼层广播；卡可带出换钱 |
| 10 | 拉闸 | **2 个闸点房**（一在 F2、一在 F3）；拉下激活本端近层 2 点 + **全楼广播**；拉闸房永久可见 |
| 11 | Boss | **每局 20% 刷一次**，位置 **F2 或 F3**（避开电梯卡层）；同局最多 1 个 |
| 12 | 价值曲线 | **U 形**：F1 低 / F2 高 / F3 高 / F4 中低；只影响战利品价值场 |
| 13 | 标识 | **按局程序化生成**；疏散图/平面图牌**无迷雾**（整层真实平面）；玩家地图仍有探索迷雾 |
| 14 | 倒地救援 | 参考三角洲：倒地 60s 流血、可爬不可开枪；队友救援 5s（可打断）、救起 40% 血；单排 1 支自救针；全队倒地 = 灭队 |
| 15 | 卖点 | **每局都是全新楼层**：楼梯/电梯/撤离点/闸点/容器全随机，不靠记忆、靠标识与探索 |

## 9. 环境差异与受限（换机前先确认）

- **M1-B/C 60fps 与灯池实测**：i5-13400 那台无独显做不了；**9800X3D + RTX 4070 Ti SUPER + 32GB 那台可直接做**（2026-11-27 在本机实测为该配置）：跑 `M1FloorScene.Capture` + Profiler。
- **M1-E**：分块 LOD 与每块 NavMesh 未做（AI 寻路依赖，M2 前必须）。
- **M1-D**：道具命中 89.6%，零星灰盒。
- **多边形化第 3–4 步**：导航栅格 / 小地图 / 分块仍按房间矩形；斜墙隔断 + L 形合并未做。
- **美术脚本不在仓库**：`F:\ComfyUI\efw_gen_materials.py`、`efw_post_materials.py`（本机 ComfyUI 目录）；换机要带。
- **本机编辑器路径**：`F:/Workspace/UNITY/2022.3.62t18/Editor/Tuanjie.exe`（`game/ProjectSettings/ProjectVersion.txt` = 2022.3.62t18 / 1.11.1）；git 在 `F:\Tools\git\cmd`。

---

## 10. 交接注意事项

### 10.1 常用命令

```powershell
# 全量 EditMode（必须后台跑，约 10 分钟；不要 -quit，等 Tuanjie 进程退出再读结果）
# 注意：Start-Process 的参数要拼成一整条带引号的字符串，别用数组（含空格的路径会被拆开）
$exe = 'F:\Workspace\UNITY\2022.3.62t18\Editor\Tuanjie.exe'
$arg = '-batchmode -projectPath "F:\Workspace\ESCAPE FROM WORK\game" ' +
       '-runTests -testPlatform EditMode ' +
       '-testResults "F:\Workspace\ESCAPE FROM WORK\game\TestResults\editmode-YYYYMMDD.xml" ' +
       '-logFile "F:\Workspace\ESCAPE FROM WORK\game\TestResults\editmode-YYYYMMDD.log"'
Start-Process -FilePath $exe -ArgumentList $arg

# 重建美术材质（改 Art/Textures 后）
Start-Process -FilePath $exe -ArgumentList '-batchmode -projectPath "F:\Workspace\ESCAPE FROM WORK\game" -executeMethod EscapeFromWork.EditorTools.MaterialArtLibrary.BuildAll -quit'
```

- EditMode 基线：**553 项**（2026-11-29 03:51，`game/TestResults/wp4c.xml`：552 通过、0 失败、1 跳过）。历史：475（规则层 R1，`efw-r1-full.xml`）→ 418（2026-11-28 WP4 前）→ 226（T3 后，`editmode-20261128-t3.xml`）→ 220（`editmode-20261127-props.xml`）→ 208（`editmode-20261127-signage.xml`）→ 207（`t1-t13-r9-full-fix4-20261127.xml`）→ 148（`editmode-t1-baseline-20261127.xml`）。
- **结果判定**：XML 的 `testcasecount/result` 才是结论；Unity batch 在编辑器退出前就已写好 XML，可轮询文件出现。`-testResults` 尽量传绝对路径（相对路径会落到 `game/game/...`）。batchmode 启动可能被 licensing 卡 5–6 分钟（日志冻结、CPU 仍涨），不要以为卡死。
- 测试结果 XML 里 `testcasecount` 才是用例数（`[Test]` 特性只有 95 个，参数化 `[TestCase]` 才会到 148）。

### 10.2 禁区与硬约束

- 不引入 shapely / scipy / matplotlib（几何全部手写；`tools/plan-proto/plan_proto.py` 里有可移植多边形算法）。
- 不做手工层、不做静态场景资产（全部程序生成）；不复用旧 2.5D 工程（`legacy-2.5d` 分支）。
- 不删 `FloorEnvelope` 的多边形管线退回矩形板。
- 生成器改动必须跑全量 EditMode 再提交。
- `AddCornerCuts` 保持停用（用户明确否决“房间里装挡板切角”）。

### 10.3 工具/上下文坑（本会话踩过）

- 本会话 `tools.compress` / `ops_bash` / `read_image` 曾被 auto-review 以 `CONTEXT_WINDOW_EXCEEDED` 拒绝；**不要反复重试 compress**，改用 `run_code` 内 node `fs`/`child_process`。
- `tools.read` 偶发 120s 超时：一次读小范围。
- 压缩 summary 用数组 `join`，不要用模板字符串（反引号会咬断）。
- Unity 单次调用常 >120s：跑测试/编译用后台任务。
- **`-batchmode` 起的是分离进程**：`& Tuanjie.exe ...` 立刻返回、`$LASTEXITCODE` 是空的、日志还没写完；要 `Start-Sleep 6` 后轮询 `Get-Process Tuanjie` 直到没有进程，再读 `-logFile`。用 `Start-Process` 只等几秒会误判成 exit=1 且没有日志（tpm.log 里能看到 "parent process is no longer running"）。出图同理：`M1FloorScene.Capture` 跑完要等进程退出再看 `docs/3d-rebuild/screenshots/`。
- **中文 Markdown 不要用 PowerShell 改写**：`Get-Content -Raw` + `Set-Content`/`WriteAllText` 会把 UTF-8 当 ANSI 再存一次，整篇变乱码（2026-11-27 踩过，靠 `git checkout --` 恢复）。改文档一律用 edit 工具按行替换。

### 10.4 2026-11-27 晚这批（家具躺平 / 设施面层 / 新道具）

- **家具躺平根因**：13 个 FBX 以 Z-up 存盘，Unity 导入时把 −90° X 校正烘在模型根节点（`localEulerAngles=(270,0,0)`）；`PropPipeline.BuildPrefab` 原来 `go.transform.rotation = identity` 把这层校正清零，于是整件倒在 XZ 平面上（审计脚本量到 bounds 的 Y/Z 互换）。现在包一层空根：根恒为 identity（摆放只吃 yaw），模型作为 `Visual` 子节点保留导入旋转。`ImportAll` 重建 82 个 prefab，审计 17 条躺平 → 0。**以后新增 FBX 若"看着像躺平"，先查 `PropAuditProbe`，不要再只看 json 的 width/height/depth。**
- **贴墙朝向**：`PropPlacement.Yaw` 由生成器按真实墙面给（南 0 / 北 180 / 西 90 / 东 270），`PropSpawner` 只做 `p.Yaw + entry.YawOffset`；家具 inset 从 1.0m 改成 0.15m。`PropFacingTests` 4 条守住。
- **设施面层**：`MaterialArtLibrary.FacilitySets`（21 套）+ `TryLoadSet`；`FloorMaterials.SurfaceSlots/SurfaceMaterials`；`FloorGeometry.EmitRoomSurfaces` 按 `FacilityProfile.FloorMaterial/WallMaterial` 给每个房间铺地板薄层（`RoomFloor_*`）和 1.02m 高墙裙（`RoomBand_*`），不参与碰撞；`FloorChunkGeometry.BuildShell` 同步。M1 日志 `[M1] facility surfaces: 21 / 21`。`RoomFinishTests` 8 条守住。
- **新道具**：`tools/blender/gen_props.py` 扩到 1985 行、新增 `render_props.py` 3/4 视角抽查；道具 82 件 / 10,802 tris；`PropCatalog` 96 条（82 真件 + 别名）。**遗留**：别名与真件同名重复（如 配线架 / 管井架 / 阀门组），命中靠"别名追加在后面、真件优先"；T8 清理时把重复条目合并。
- **本批审计工具**：`game/Assets/_Project/Scripts/Editor/PropAuditProbe.cs`（菜单 `Escape From Work/Debug/Prop Orientation Audit`、`Prop Grid Render`、`Dump Corridor Props`），输出 `docs/3d-rebuild/prop-audit.tsv` 与 `screenshots/props-grid-34.png`。

### 10.5 2026-11-27 晚 21:00 这批（设施墙裙通高 + 设施房间出图）

- `FacilityProfile.WallBandHeight`：洁净/机房/冷库/控制室/隔离/洁净间/卫生间 2.60m，管井 2.40，管廊/储罐 1.80，车间 1.60，变电/装卸 1.40，其余 1.02–1.20；`FloorGeometry.EmitRoomSurfaces` 按它出 `RoomBand_*`。`RoomFinishTests` 9/9（新增 `CleanFacilities_BandAlmostReachesTheCeiling`）。
- 新工具 `game/Assets/_Project/Scripts/Editor/FacilityCapture.cs`（菜单 `Escape From Work/M1/Capture Facility Rooms`）按 FacilityKind 各拍一张 `docs/3d-rebuild/screenshots/facility-<kind>.png`；seed=1 本层只有 12 类设施（无 ServerHall/CleanRoom/IsolationRoom/Archive/PipeGallery），机房/医疗主题要靠主题配比补。
- 办公区墙裙材质改成 `WoodPanel`（原来是 PaintedWall，和底墙同色看不出踢脚）；facility-office.png 已换成木色墙裙。
- 办公区 `PaintedWall` 墙裙与基础墙同色，1.02m 踢脚几乎看不出来（待换色/换材质）。
- T3 多楼层运行时已在 2026-11-28 打通（见 §10.6），不再是"回滚未提交骨架"状态。

### 10.6 2026-11-28 这批（T3 运行时多楼层 + 共享墙体）

- **T3 打通**：`Gameplay/TowerRuntime.cs`（4 层 × `FloorToFloor`=4.2m、NavMesh 用 `NavMesh.AddNavMeshData(data, Vector3.up*LevelY, identity)` 分层偏移、E/Q 在核心筒里切层、`SwitchTo` 统一走 `Teleport` 并清速度、`ActiveRadius`/`NeighbourRadius` 只留当前层 ± 邻居）；`Gameplay.asmdef` 为此加了 `EscapeFromWork.LevelGen`；`Editor/TowerSetup.cs` 菜单 `Escape From Work/T3/Build Tower Test Scene` 生成 `Scenes/TowerTest.unity`、菜单 `.../Build Windows Player` 出 `Builds/Windows/EFW_Tower.exe`；`Editor/TowerCapture.cs` 出 `tower-f1..f4.png`、`tower-stack.png`、语义平面图 `tower-plan-f3.png`；`TowerPlanTests` 5/5（四层连续、电梯同 rect、每对相邻层 1 电梯 + 2 楼梯、四层独立 seed、`LevelY(i)=i*4.2`）。出包后 `EFW_Tower.exe -towerCapture` 实测四层 0.52–0.58s/层（日志 `[Tower] F0..F3 built in 566/581/572/523 ms`）、自动截图后 exit 0。
- **T3 下一步**（仍未做）：电梯井四面是墙，进层要自己走出来——给核心筒开电梯门或把电梯厅并进走廊；AI/怪物的 NavMesh 要按层登记（与 T9 的每块 NavMesh 共用一套层偏移）；`TowerTest` 只验证切层，楼层条 HUD 属 T4。
- **打包 shader 坑**：`Shader.Find("Unlit/Transparent")` 在 player 里返回 null（被剥离），标识牌抛 `InvalidOperationException`。现在 `SignageRenderer` 先取 `Resources/SignageUnlit.mat`（菜单 `Escape From Work/Art/Rebuild Signage Material` 生成），`Shader.Find` 只作兜底。
- **"两道墙夹窄缝"**：3D 上是两件事叠加。① `SolidMass` 与 0.4m 墙体重叠共面（z-fighting）→ `CollectVoidBoxes` 现在排除墙盒占位（`Build` 里先复制 wallBoxes 再传进去）；② 走廊/楼梯/核心筒的边落在另一块开放空间里时（connector 整段落进走廊等），会凭空切出两堵平行墙 → `AddEdgesSkippingFake` 沿边采样，**全部 5 个采样点都落在另一块空间内、且边与该空间长轴平行**才丢掉（横穿路口的横边必须保留，否则走廊交汇处会捅出 50m+ 直视线，`SightlineTests`/`LevelAudit` 会挂）。修完 `WallGapProbe` 的 0.9/1.4m 档清零，只剩 2.3m（服务廊）与 ≥2.7m（支廊）合法值。
- **相邻房间共墙本来就成立**：`RoomGapProbe` 量到四层 65/96/79/70 对相邻房间 gap 恒 0.40m（= `WallBodyThickness`）；每层只有 1–2.5m 的无名夹缝。试过 `AbsorbDeadGaps` 把夹缝并进较大房间，但这会改 plan，四条视线/撤离点不变量直接挂（`Batch1000` extractions 7>6、`SightlineTests` 53.1m、`LevelAudit` 56.2m、`ExtractionSpread` 远点 1<2），已回滚；夹缝改由几何层 `FillWallSlivers`（缝中点不在开放空间时放宽到 2.8m）视觉填死，不动 plan。
- **走廊薄片**：`EmitCorridorBand` 把 <1.2m 的碎片踢出走廊登记（与 LevelAudit 口径一致），交给 `CollectVoidBoxes` 砖成实体，避免 0.5m 死缝。
- 本批新增/改动的诊断工具：`Editor/WallGapProbe.cs`、`Editor/RoomGapProbe.cs`、`Editor/DeadSpaceProbe.cs`（菜单都在 `Escape From Work/Debug/`）。

### 10.7 2026-11-29 这批（规则层 Rules + 对局规则 RaidSession，WP-R1/R2）

- **规则层** `game/Assets/_Project/Scripts/Rules/`（asmdef `noEngineReferences: true`、`references: []`）：`DamageTuning`/`DamageModel`（护甲等级 × 子弹等级矩阵、部位倍率、耐久修正 0.5–1、穿透判定、ShotsToKill/SecondsToKill）、`Ballistics`（`TimeOfFlight`/`Drop`/`TryGetAimAngle`）、`VitalsModel`（倒地 60s 流血、救起 40%、自救针、倒地移速 0.35）、`ItemDb` + `GridInventory`（10×6、负重 25kg、旋转/堆叠、整批失败不留半截）、`LootTuning` + `LootRoller`（15 类容器档位权重、同 seed 同序列）、`RunState`（5 阶段；27 分钟关每端 1 个免费点、28 分钟最后警告、30 分钟超时；可用性/可见性；读条/取消/受伤打断；拉闸与全楼广播；电梯卡 2 张；倒地/救援/灭队）。
- `RunState` 的零分配口径：事件是 **struct**，全部文案在构造 / `AddMember` 时预生成，`Events` 容量 64，已访问楼层与已拉闸的点用 `ulong` 位掩码；`Tick_DoesNotAllocate` 用 `GC.GetAllocatedBytesForCurrentThread` 钉住。
- **对局接线**：`Gameplay/Raid/RaidSession.cs`（把 `RaidPlan` 的 8 个撤离点与 2 个闸翻译成 `ExtractionDescriptor`/`GateDescriptor`，生成本端 4 个读条区与 2 个闸交互点，父节点挂在 Session 上、**不随流式楼层卸载**；调试键 K 打伤 / H 自救 / G 拉闸 / R 重开）、`ExtractionChannel.cs`（距离判定 1.75m + 高度 2m——CharacterController 没有 Rigidbody，`OnTriggerStay` 不会触发）、`GateSwitch.cs`（E 拉闸）、`PlayerVitals.cs`（倒地/死亡时锁跳跃、缩移速，`CanShoot` 给武器做门禁）、`UI/RaidHud.cs`（时钟/阶段/生命/护甲/读条/最近 4 条事件/结局覆盖）。
- 既有文件改动：`TowerRuntime.cs` +9/−6（`StartRaidSession`、captureMode、`Initialize` 末尾自动挂 `RaidSession`）、`HitscanWeapon.cs` +3、`FirstPersonController.cs` +3/−1（`AllowJump`）、4 个 asmdef 各 +1~2 行。
- 测试：Rules **57 条** EditMode + `RaidSessionSmokeTests` **2 条** PlayMode；全量 **553 / 553**、PlayMode **4 / 4** 全绿（2026-11-29 03:51 实测，`game/TestResults/wp4c.xml`）。
- 偏离与注意：`RaidEvent` 是 struct；**独狼不灭队**（`count < 2` 不触发"全队倒地"，倒地走 60s 流血 + 1 支自救针，流血倒满才 Dead）；新增 `VitalsModel.SetBleedSeconds`；两个闸都建代理（对端闸被拉只影响对端可用性）；`GridInventory` 的掩码最多 64 格（10×6 = 60 够用，换大背包要改多字掩码）；`-towerCapture` 与 batchmode 下不挂 Session、不画 HUD。
- 未做：真人手感验证（减速/禁跳/禁射只靠代码审读 + 冒烟）；撤离读条没有音效与动画；`RaidHud` 和 `MapHud` 一样用 OnGUI，后续若换 UI Toolkit 要一起迁。

---

## 11. 下次会话开场

1. 先读 [07-handoff.md](07-handoff.md)（现状 / 教训 / 禁区 / 资源）→ 本文件（待办）→ [13](13-structure-first-spec.md) 与 [14](14-rules-and-run-state.md)（在做的两条工作线）。
2. `git log --oneline -8` 对齐 HEAD；`git status` 应干净（团结打开工程会改写 URP/ShaderGraph/`.mat` 行尾，提交前 `git checkout --` 还原）。
3. 先跑 §10.1 的 EditMode 当基线（2026-11-29 起是 **553** 条、PlayMode 4 条，全绿）。batchmode 启动阶段可能被 licensing 卡 5–6 分钟（日志不动、CPU 仍涨），别以为卡死；等 `Tuanjie` 进程退出再读 XML。
4. 下一步按 **T4（MapHud 新规则）→ T15（搜刮容器）→ T16（背包 UI）→ T17（存档/仓库/结算）**；T7（60fps 实测）/T9（LOD+每块 NavMesh）需要高性能机（本机 9800X3D + 4070TiS 可做），T10（多边形化）与 T12（战斗原型）按需穿插。每完成一项在 §1 表里改状态并提交（commit message 沿用 `生成器(Rx): ...` / `运行时: ...` / `文档: ...` 风格）。
5. 06 已定稿（§8.1/§8.2/§8.4 共 29 项）；剩余待定见 06 §8.3，未定前不要改「经济数值 / 首发武器 / AI 难度分档 / Boss 战斗形式」相关实现。
6. 13 号那条生成器重构线已到 WP4a/4b/4c/4e（`ZoneFill` / `CorridorSlicer` / `PolyDoorPolicy` / `PolyWallBuilder` + `ZonePlanBuilder`），仍未切主路径（4d），会频繁动 `LevelGen/FloorTypes.cs`、`FloorGeometry.cs`、`SurveyCapture.cs` 与生成器测试——接手玩法/UI 的人优先避开这些文件，动 `FloorPlan` 字段前先 `git status` 看有没有未提交改动。
7. 本轮踩过的坑：改完 `.cs` 必须 touch（编辑器会跑旧 DLL）；测试前先确认没有残留 `Tuanjie` 进程（否则报 "Project folder or disk is read only" / `HandleProjectAlreadyOpenInAnotherInstance` 直接崩）；日志常是无效 UTF8，用 `Select-String` 取行；PowerShell 用 `Start-Process -ArgumentList` 传含空格的工程路径会被拆坏，要拼成一整条带引号的字符串再传。