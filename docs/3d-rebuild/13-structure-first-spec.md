# 13 · 生成器骨架重构规格（区域先行 / 非轴对齐）

状态：**v3，WP1–WP3d 与 WP4a/4b/4c/4e 已落地（2026-11-29 提交 `b00920b`）；WP4d 主路径切换与 WP5/WP6 未做**  日期：2026-11-28 / v3 2026-11-29  前置：00/02/05/06/11

> v2 变更：按用户 2026-11-28 的纠正，组织原则从"斜向主脊"改为**"先划大区域 → 每区各自生成 → 区域间合理连通"**。主脊 / 环不再是显式概念，而是区域边界走廊网的副产品。

## 0. 为什么要做

现状诊断（2026-11-28）：`FloorGenerator` 是轴对齐 BSP 先把整层切完，后面二十来个 pass 在给它擦屁股。走廊按 BSP 父节点面积分级，分区只是四象限贴纸，地标零实现。F3 平面图 = Mondrian，玩家找不到主街，每个翼楼长得一样。

用户拍板的两个痛点：**房间太方正，不要轴对齐**；**走廊布局不合理**。

用户给的组织原则：

1. **先划分大区域**——整层 200×160 先切成 5–9 个大块，切线带角度
2. **根据区域再生成**——每个区域按自己的功能 / 语法 / 朝向，填房间、布区内走廊、放区域地标建筑
3. **区域间合理连通**——区域边界上跑主走廊，区内走廊接到边界走廊，形成"边界主街 → 区内主廊 → 区内支廊"的层级和环路

这和原型（`tools/plan-proto/plan_proto.py`）的 A/B 结论一致：**"分区各用一套语法"才是打破同质化的关键**（非矩形 32% → 57%），整层转一个角度无效。

## 1. 目标 / 非目标

**目标（第一期）**
- 区域划分带角度，房间不再全是轴对齐矩形：20 个 seed 非矩形率 ≥ 50%，每层至少 2 个区域明显斜（|Yaw mod 90°| > 5°）
- 走廊三级由结构决定：**边界走廊**（4.8 / 3.6m，沿区域共享边）→ **区内主廊**（3.6m）→ **区内支廊**（2.7m）；不再由 BSP 父节点面积决定
- 每个区域有自己的功能主题（数据中心 / 制造 / 冷链 / 办公 / 医疗 / 仓储 / 行政）和语法；相邻区域主题不同
- 1–2 个区域带**区域地标建筑**（该区域的主功能大厅：服务器大厅 / 车间 / 冷库大厅 / 装卸大厅 / 中庭 / 入口大厅）
- 区域邻接图连通；每个区域 ≥ 2 条边界走廊（不出现死胡同区域）；区内每条走廊都接到边界走廊或地标环廊
- 规则类测试全部保持通过；三个审计不退化：Sightline ≤ 45m、LevelAudit 零违规、RoomScale 中位 90–130㎡
- 确定性不变：同 seed 同结果，只用 `System.Random`

**非目标（第一期不碰）**
- 切片（封死区渲染、带形变化）
- 楼梯位置逻辑（仍是 `StairGraphPlan` 当 keep-out）
- 撤离 / 闸点 / 电梯卡逻辑（`ExtractionPlan` 原样）
- 设施语法反过来塑形普通房间——只做地标大厅按主题出、普通房间贴标签
- 不引入任何外部依赖

**和设计文档的口径差**（需要知道）：00 §6 的"一脊一环"在这里落成"区域边界走廊网"，不再有显式的脊 / 环对象；"每层 1–2 地标"落成"1–2 个区域带主功能大厅"。

## 2. 目标数据模型（`FloorTypes.cs`）

现有 `Room.Outline` 已经是权威字段（墙 / 地 / 导航 / 小地图都以它为准）。走廊要从 `RectF` 升级成多边形。

| 类型 | 新增 | 保留 / 降级 |
|---|---|---|
| `Room` | `float Yaw`（rad，0 = 轴对齐） | `Outline` **必填**（轴对齐时 = `RectPoly`）；`Rect` 降级为 AABB |
| `Corridor` | `Vector2[] Outline`（CCW）、`float Yaw`、`Vector2 Dir`（单位长轴方向）、`float Length`、`float Width`、`CorridorRole Role`（Boundary / ZoneMain / ZoneSub / LandmarkRing） | `Rect` = AABB；`Vertical` 弃用（字段保留一版） |
| `Door` | `Vector2 Normal`（单位，从房间指向目标） | `Side` 保留，填 Normal 最近轴（老消费者过渡） |
| `Zone` | `List<Vector2[]> Pieces`（**权威**：凸块集合）、`Vector2[] Outline`（**仅单块时有值**，多块写 null）、`float Yaw`、`FloorTheme Theme`、`string Grammar`、`bool HasLandmark`、`FacilityKind LandmarkKind`、`float Area`、`ZoneState State` | `Rect` = AABB；`Prototype` 弃用 |
| 新增 `ZoneAdjacency` | `int A, B`、`Vector2 Start, End`（共享边段）、`int CorridorIndex`、`bool Main` | |
| 新增 `Landmark` | `int ZoneIndex`、`FacilityKind Kind`、`Vector2[] Outline`、`RectF Rect`、`int RingCorridorIndex`（-1 无环） | |
| 新增 `FloorGrammar` | `Id`、`MinRoomArea`、`MaxRoomArea`、`CorridorSpacing`、`CorridorWidth`、`YawJitter` | 每区域一份（`StopPTable` 在 WP4 由全局表 × 主题系数给出，不进语法表） |
| `FloorPlan` | `List<Zone> ZoneRegions`（分区结果，WP3b 写，WP4 才成为权威）、`List<ZoneAdjacency> Adjacencies`、`List<Corridor> ZoneBoundaries`、`List<Landmark> Landmarks` | 既有 `Zones` 四象限保留到 WP4 |

**多边形口径**：区域用 `Pieces`（凸块集合）表示，`Outline` 只是"单块时方便画图/兼容老消费者"的缓存。所有裁剪 / 包含 / 共边判定都只对凸块做，多块区域取"任一块包含" / "任一对块的最长共边"。

原因（WP2c 实测）：`PolyGeom.SplitByLine` 是半平面裁剪，对凹多边形（楼板缺口/斜角）切一刀可能切出**多个不连通片**；若把它当"一个多边形"继续处理，`Contains` 和后续裁剪都会错。所以划分算法必须按"片"处理并按共享边聚成连通块——见 WP3b 的切分规则。

**已知缺陷（不阻塞，WP4 修）**：`AddRoomClipped` 现在对"被楼板缺口切成多块"的房间只保留最大块，其余变成实心体。WP2c 实测 seed 1 有 23 处、共 822 ㎡（占楼板 2.6%）的这类实心补丁——3D 里是墙不是坑，但说明**房间并没有真正铺合楼板**。WP4 的区内填充必须按凸块逐块成房，不许再用"取最大块"。

## 3. 工作包

依赖：**WP1 → WP2 → WP3 → WP4 → WP5 → WP6**。WP1 / WP2 可并行。每包独立提交、独立验收。

概念上顺序是"划区域 → 区域内生成 → 区域间连通"；**实现上边界走廊要在 WP4 之前先占位**（WP3 末尾），否则会把贴边的房间切烂。

进度（2026-11-29）：WP1 ✅、WP2 ✅、WP3/WP3d ✅、WP4a `ZoneFill` ✅、4b `CorridorSlicer` ✅、4c `PolyDoorPolicy` ✅、4e `PolyWallBuilder` + `FloorGeometry.UsePolyWalls` ✅、区域管线入口 `ZonePlanBuilder.Build(seed)` ✅（`spec.ZoneDriven = true`，`ZoneAxonRender` 与测试已用它出图/验收）。**未做**：4d 把 `FloorGenerator.Build` 主路径切到区域管线并重生成 `audit-seeds-1-20.txt`、WP5（`RoomDoorPolicy`/`CorridorBreaks` 收尾）、WP6（共线墙聚类与清理）。

### WP1 几何原语（新增 `LevelGen/PolyGeom.cs`，纯函数，零行为变化）

只许 `UnityEngine.Vector2` / `Mathf`（和 `Room.Outline` / `EnvelopeShape` / `RectF` 同口径，纯数学结构体）和 `RectF`；**不许** `UnityEngine.Random`、`GameObject`、`MonoBehaviour`、任何场景 API。单位米，多边形一律 CCW。（v2.1 修正：原文写 `System.Numerics`，与现有 LevelGen 全部用 `UnityEngine.Vector2` 不兼容。）

```
// 基本
static float Area(Vector2[] p);  static bool IsCcw(Vector2[] p);  static Vector2 Centroid(Vector2[] p)
static bool Contains(Vector2[] p, Vector2 q)
static Vector2[] RectPoly(RectF r)
static Vector2[] OrientedRectPoly(Vector2 center, Vector2 dir, float length, float width)
static Vector2[] Simplify(Vector2[] p, float tol)
static RectF BoundsOf(Vector2[] p)

// 裁剪 / 切分（区域划分的核心）
static Vector2[] ClipHalfPlane(Vector2[] subject, Vector2 a, Vector2 b)   // 保留左侧 (a→b)
static Vector2[] ClipConvex(Vector2[] subject, Vector2[] convexClip)
static Vector2[] IntersectConvex(Vector2[] a, Vector2[] b)
static (Vector2[] left, Vector2[] right) SplitByLine(Vector2[] p, Vector2 o, Vector2 dir)
static List<Vector2[]> ConvexDecompose(Vector2[] p)                       // 可转发 FloorEnvelope.Pieces 做法

// 邻接（区域连通 + 门策略的核心）
static bool ColinearOverlap(Vector2 a1, Vector2 a2, Vector2 b1, Vector2 b2, float tol, out Vector2 s, out Vector2 e)
static SharedEdge? FindSharedEdge(Vector2[] p, Vector2[] q, float tol = 0.05f, float minLen = 1.0f)
   // SharedEdge { Vector2 Start, End; Vector2 Normal /*p→q*/; float Length }  取最长一条

// 反推
static OrientedRect FitOrientedRect(Vector2[] p)     // 最小面积外接矩形；{Center, Dir, Length, Width}
static Vector2 PrincipalDirection(Vector2[] p)       // PCA 主方向
static float DistanceToEdge(Vector2[] p, Vector2 q)
```

验收：新增 `tests/EditMode/PolyGeomTests.cs` ≥ 15 条（面积 / 包含 / 半平面裁剪 / 切分 / 共线重叠 / 旋转矩形往返 / 共享边法向 / PCA）。**不碰任何现有文件**。

### WP2 栅格与审计去轴对齐（`FloorValidator` / `LevelAudit` / `SightlineAudit`）

拆成 2a / 2b 两个提交：

**2a 数据模型先行（零行为变化）**：`FloorTypes.cs` 加 `Room.Yaw`、`Corridor.Outline/Yaw/Dir/Length/Width/Role`（新增 `CorridorRole` 枚举）、`Door.Normal`；`FloorGenerator.Generate` 末尾统一调 `FloorPlan.NormalizeSpaceFrames()`，从 `Rect` / `Side` 回填（`Outline = PolyGeom.RectPoly(Rect)`、`Dir = Vertical ? (0,1) : (1,0)`、`Normal = Side` 对应轴向量），**不动任何消费者**。新增 `SpaceFrameTests`。原有测试必须全绿。

**2b 消费者切换（输出不变）**：

- `FloorValidator.BuildGrid`：房间按 `Outline` 栅格化（格心 `Contains`），走廊按 `Corridor.Outline`，门洞沿 `Door.Normal` 开
- `LevelAudit`：`CorridorVertical(c)` → `CorridorAxis(c)` 返回 `c.Dir`；along = `dot(p, Dir)`，across = `dot(p, Perp)`；`OnLongWall` 改为"门心到走廊长边 ≤ 0.75 且门法向 ⊥ Dir"
- `SightlineAudit`：已盒化，走廊采样点改用 `Outline`（车道沿 `Dir` / `Perp`）

**硬性要求：对当前轴对齐 plan 输出一致（计数 / 索引完全相同，浮点 |Δ| ≤ 1e-3）。** 2b 的第一个提交只能是 fixture（seed 1..20 的 `FloorReport` + `SightlineAudit.Report` + 栅格校验和，`.txt` 每 seed 一行，`InvariantCulture` `R` 格式），再改代码；新增 `AuditRegressionTests`。**禁止弱化任何现有测试断言。**

### WP3 区域划分 + 边界走廊（新增 `LevelGen/ZonePartition.cs`、`LevelGen/ZoneConnect.cs`）

拆成 **3a / 3b / 3c** 三个可独立验收的包（工人能力与验收粒度考虑）：

- **3a 主题池与语法库（纯数据，零行为变化）**：`FloorTheme` 末尾追加 Logistics / Utilities / Control / Infrastructure / Living 共 12 个主题；`ThemeProfile.cs`（每主题签名：主色 / 光温 / 地面墙裙材质 / 价值档 / 道具密度 / 合法语法 / 地标种类 / 签名设施）；`GrammarLibrary.cs`（8 套语法参数表）；`RaidThemePlan.cs`（整局 4 层主题预算：主主题互不相同、同主题 ≤3 次、地标种类整局唯一，由 `SlicePlanner` 抽取后经 `FloorSpec.RaidThemes` 下发）。**这一包不接生成器**，平面图必须逐像素不变。
- **3b 区域划分（第一版纯新增，不动 `plan.Zones`）**：`ZonePartition.Split(plan, spec, rng)` 在 `FloorGenerator.Generate` 末尾对选中的 best 平面跑，把楼板切成 5–9 块，写新字段 `plan.ZoneRegions`（`Pieces` 权威、`Rect` 存外接矩形）；**`plan.Zones` 的四象限、`ZoneIndexAt`、`FacilityGrammar.ThemeAt`、`Assign` 全部不动** —— 区域要到 WP4 才成为生成权威，所以这一包对既有平面必须零行为变化（fixture 20 seeds + 平面图 PNG 逐字节不变）。rng 用独立流 `new System.Random(seed*4517+attempt*97+3)`，不碰 `Build` 的 rng。
- **3c 边界走廊**：`ZoneConnect.Carve` 算邻接 + 介数定宽 + 沿共享边的 `OrientedRect` 走廊几何，存成 `plan.ZoneBoundaries` / `plan.Adjacencies`。**先只算几何、不进 `plan.Corridors`**——`CorridorBreaks` 现在会按轴对齐重排所有走廊，边界走廊要到 WP4 才物化。

**3b 的切分规则（关键，别照文档写成"一刀两块"）**

`PolyGeom.SplitByLine` 是半平面裁剪，对凹多边形切一刀可能切出多个不连通片。所以区域内部表示为"凸块集合"，切一刀的算法是：

```
对区域内每个凸块 SplitByLine → 左片组 / 右片组（半平面 ∩ 凸块 = 凸块，始终合法）
每侧按 FindSharedEdge 共边（容差 0.05）并查集聚连通 → 每个连通片组 = 一个新区域
一次切分可能产出 2 个以上区域（合法，区域计数按连通片算）
校验：每片面积 ≥ MinZoneArea(1800)、`FitOrientedRect` 最大凸块的长宽比 ≤ 3.5、每片至少 1 个凸块
keepOut（核心筒 / 楼梯）不许被切：任一侧若含 keepOut 中心，该侧必须包含 keepOut 全部角点，否则重试
失败 20 次放宽长宽比到 4.5 再试 10 次，仍失败换区域
```

**朝向规则（2026-11-28 用户拍板修正，替代原"每块各转一个角度"）**

整层只有一个基准朝向 `FloorBaseYaw`（默认 0°，由 `RaidThemePlan` 每层给 −4°…+4° 的轻微差异），**区域不再各自旋转**：

- `Zone.Yaw = FloorBaseYaw + clamp(Grammar.Jitter, −6°, +6°)`；每层**最多 1 块**偏离基准超过 3°
- tilt 语法只在**局部**生效（该区域内部的房间网方向 / 一条内廊的方向），不旋转整块区域；`tilt+14` / `tilt−9` 降级成"局部斜网"（倾斜带占该区 ≤30% 面积）
- 迷宫感靠 **房间尺寸分布 + 走廊网 + 错位** 解决，不靠角度差；验收断言：全部 `|Zone.Yaw − FloorBaseYaw| ≤ 6°`、≥2 块 `|ΔYaw| ≥ 2°`（保留轻微错动，但不再"每块一个朝向"）

切点 = 该区域面积加权质心 + 高斯偏移（σ = 0.15·√面积）；切向 = `PrincipalDirection` 的块 + rng ∈ (15°, 75°)（永远斜着切，不和主方向平行）。区域数 N = 5 + rng.Next(5)。

分配：`Theme` 从 `spec.RaidThemes.Palette[spec.FloorIndex]` 三个候选里分，主主题承担 ≥ 60% 面积；**相邻区域主题不同**（重试）；`Grammar` 从该主题 `ThemeProfile.Grammars` 里抽，**同主题的两块必须用不同语法**；`Yaw` = `FloorBaseYaw + clamp(Grammar.Jitter, −6°, +6°)`，写进 `Zone.Yaw` 供 WP4 局部坐标系用（区内房间网与内廊方向），**不旋转整块区域**；`HasLandmark`：面积最大的 1–2 块，`LandmarkKind` 直接取 `spec.RaidThemes.FloorLandmark[spec.FloorIndex]`（整局唯一由 `RaidThemePlan` 保证）。

`GRAMMAR_LIBRARY`（移植原型 8 套，参数为初值，WP4 调）：

| 语法 | MinRoomArea | MaxRoomArea | CorridorSpacing | CorridorWidth | YawJitter |
|---|---|---|---|---|---|
| grid 阵列网格 | 40 | 90 | 16 | 2.7 | ±3° |
| cubicle 小隔间 | 25 | 60 | 12 | 2.7 | ±3° |
| gallery 管廊窄间 | 18 | 70 | 10 | 2.7 | ±2° |
| strip 长条仓区 | 120 | 400 | 24 | 3.6 | ±4° |
| span 无柱大跨 | 200 | 900 | 0 | 2.7 | ±5° |
| hall 展厅 | 150 | 500 | 0 | 2.7 | ±5° |
| tilt 局部斜网 (+14°) | 40 | 130 | 16 | 2.7 | +5°（局部带真 +14°） |
| tilt 局部斜网 (−9°) | 45 | 140 | 16 | 2.7 | −5°（局部带真 −9°） |

> `YawJitter` 是相对整层基准 `FloorBaseYaw` 的抖动，一律 clamp 到 ±6°；tilt 语法的真实角度只作用于区内一条局部倾斜带（≤30% 面积），不旋转整块区域。

**3a′ 整局区域预算**（防"一局里四次数据中心"——`SlicePlanner` 协调，`FloorSpec` 下发）

区域性格不是单一主题，是 **主题 × 语法 × 朝向 × 密度** 的组合，再加 06 §5 的"相邻区域层高 / 地面材质 / 主色至少两项不同"。整局 4 层一起算账：

- **每层一个主主题**，4 层主主题互不相同（"服务器层""冷库层""车间层""行政层"——楼层本身成为记忆锚点）；一层内 ≥ 60% 面积是主主题，其余是 1–2 个副主题
- **同主题整局 ≤ 3 次**，同层 ≤ 2 次且不相邻
- **地标大厅整局唯一**：一局只有一个 ServerHall / 一个 Workshop……大厅本身成为"这局"的导航锚点（"服务器大厅在 F2"）
- **主题 → 语法多对多随机**：两个同主题区域必须用不同语法（数据中心一块 span 一块 grid），朝向各抽各的
- `Zone.Value`（第一版只算不消费）：主题基准值 × 距本端出生区步行距离，给后面战利品 / AI 密度用；高价值区域自然落在离出生端远的位置——这是"紧张"的空间来源，不是新鲜感

实现上（WP3a 已落地）：`SlicePlanner.Generate` 在调 4 次 `FloorGenerator.Generate` 之前 `RaidThemePlan.Draw(seed)`，结构 = `Dominant[4]`（互不相同）+ `Palette[4][3]`（每层 3 个候选，含主主题，同主题整局 ≤3 次）+ `FloorLandmark[4]`（恰好 2 层有地标，种类整局唯一，`FacilityKind.None` 表示无），塞进每个 `FloorSpec.RaidThemes`；`ZonePartition.Split` 读预算而不是自己抽。

**3a″ 主题池扩容 + 区域状态**（m00216 决策：**buildingSeed 每局重抽**，楼不持久）

可学性从楼级挪到类型级：玩家跨局学的是"怎么读一个区"（光色 / 地面 / 道具剪影 / 价值档 / 危险源），不是"背一张图"。所以每个主题的**签名必须跨局稳定**，而主题的数量决定这个学习有多深。

- **主题 7 → 12**，全部从现有 18 种 `FacilityKind` 分组得来，不新增内容：Office 办公 / Admin 行政 / DataCenter 数据机房 / ColdChain 冷链 / Manufacturing 制造 / Medical 医疗 / Storage 仓储 / **Logistics 装卸物流**（LoadingDock，truck dock + 托盘 + 宽门）/ **Utilities 变电储罐**（Substation + TankRoom，危险源 + 电力事件相关）/ **Control 中控安防**（ControlRoom + ServerRoom + Archive，"大脑"）/ **Infrastructure 管廊管井**（PipeGallery + Riser，窄、竖、闷）/ **Living 生活区**（LivingPod + Toilet）。每个主题一张 `ThemeProfile`：主色 / 光温 / 地面墙裙材质（T5 已有 21 套设施面层）/ 价值档 / 道具密度 / 合法语法集 / 地标种类 / 签名道具
- **区域状态**（同几何换皮，最便宜的多样度）：每区 roll 一个 `ZoneState ∈ { Normal, PoweredDown（应急灯、黑、NeedsPower 撤离失效）, UnderRenovation（围挡 + 脚手架 + 封锁带，复用 SealedArea 道具）}`；第一版只做 Normal + PoweredDown + UnderRenovation
- 账：12 主题 × 3 状态 × 每主题 3–4 套合法语法 ≈ **每个区域槽 100+ 种观感**；一局 ~24 槽、每主题 ≤3 → 每局用 **≥8 个不同主题 = 12 选 8 的子集每局不同**——"这局没有医疗区"本身就是紧张（没药），是经济层面的新鲜感，不只是视觉
- 代价说明：新主题的光 / 材质变体是主要成本，但 5 个新主题的设施面层在 T5 已有，分组即可；状态只碰光照与道具摆放，不碰几何
- `RaidThemePlan` 随 buildingSeed 每局重抽；`TowerRuntime.Initialize` 的种子来源改为对局种子（一行改动，工作包不动）

**3c 边界走廊 + 过渡带**（`ZoneConnect.Carve(zones, rng)`，**第一版只算几何，不进 `plan.Corridors`**）

```
邻接：每对 (i<j) 用 FindSharedEdge 找共享边 ≥ 6m → ZoneAdjacency
区域图介数：节点 = 区域，边 = 邻接；按最短路径经过次数排序，前 40% 的邻接 Main=true (4.8m)，其余 3.6m
过渡带（2026-11-28 用户要求"不同区域中间要有过渡区域，不然切换太生硬"）：
  沿缝长 12–24m、垂直缝深 8–14m 的矩形，跨缝居中，从两侧区域各挖一半
  邻接长度 ≥ 20m 时至少 1 个；< 20m 时 50% 概率 1 个；每层总计 ≥ 3 个
  独立空间（Role = Transition，不进 Corridors）：内部只放开阔门厅 + 门 + 可选 6×6 服务核，不让房间进来
边界走廊：沿共享边段的 OrientedRect，居中，长 = min(L − 2, 36)，宽 = w，Role = Boundary
  走廊与过渡带重叠的部分归过渡带，不重复计面积
让边：用走廊/过渡带的 footprint 对两侧区域的每个凸块做"凸多边形减凸矩形"（**不要整缝半平面切**）
交汇：边界走廊端点 3m 内有另一条边界走廊 → 端部外延 w/2 自然搭接
校验：区域图连通；每块 ≥ 2 条边界走廊或过渡带贴着；过渡带不压 keepOut；区域+走廊+过渡带覆盖 ≥ 99.5%
```

### WP3d 朝向统一 + 过渡带（2026-11-28 用户拍板，接在 3c 之后）

用户的修正："整体朝向不要完全不一致，我想的是通过调整上下左右和房间大小来解决过于像迷宫的问题"。

- **3d-1 朝向统一**：`FloorBaseYaw`（每层 −4°…+4°）进 `RaidThemePlan`；`Zone.Yaw = base + clamp(Grammar.Jitter, ±6°)`；每层最多 1 块偏离基准 >3°；tilt 语法只在区内一条局部倾斜带（≤30% 面积，+14°/−9°）生效，**不旋转整块区域**。断言：全部区域 `|Yaw − base| ≤ 6°`，且 ≥2 块 `|ΔYaw| ≥ 2°`。
- **3d-2 过渡带几何**：见 3c；新增数据 `ZoneTransition { Id, AdjacencyIndex, Poly, Kind(Lobby|ServiceBay), AlongSeam }` 与 `FloorPlan.Transitions`；过渡带的四边各开至少 1 道门通向两侧区域，门宽 2.4m（双开门）。
- **3d-3 过渡带填充**：由 `ZoneFill` 单独处理——不切房间，只放柱网/门/可选服务核；地面、吊顶、光温取两侧主题的混合（过门后至少 **一项** 可感知地不同），层高取两侧较高者。
- **3d-4 验收**：每层 ≥3 个过渡带；≥70% 的邻接带过渡带；过渡带不与房间/走廊重叠；新图 `plan-N-transition.png`（过渡带高亮 + 两侧主题色）与 `plan-N.png` 中的过渡带用独立颜色。


验收（按包拆开）：

- **3a**：`ThemeGrammarTests` ≥12 条（12 条主题数据完整、8 套语法参数合法、每条语法至少被 1 个主题引用、`RaidThemePlan` 六条预算规则 + 确定性）；**平面图 6 张 PNG 与基线逐字节相同**（`game/TestResults/survey-baseline/` 已有基线，重跑 `SurveyCapture.CapturePlans` 比 SHA256）。
- **3b**：新增 `ZonePartitionTests`——区域数 5–9、面积和 = 楼板面积（±0.5 ㎡）、块间无重叠、每块全在 `FloorEnvelope` 内、相邻主题不同、同一层同主题 ≤2 块、主主题 ≥60% 面积、全部区域 |Yaw − FloorBaseYaw| ≤ 6° 且 ≥2 块 |ΔYaw| ≥ 2°、核心筒 / 楼梯不被切、同 seed 同结果；**既有 `AuditRegressionTests` fixture 与 6 张 PNG 逐字节不变**；SurveyCapture 新增输出 `plan-N-zones.png`（区域按主题色、边界走廊粗线、邻接细线），`plan-N.png` 不变。
- **3c/3d**：新增 `ZoneConnectTests`——邻接图连通、每块 ≥2 条边界走廊或过渡带贴着、边界走廊不压 keepOut、介数前 40% 宽 4.8m 其余 3.6m、同 seed 同结果；`ZoneTransitionTests`——每层 ≥3 个、≥70% 邻接有过渡带、过渡带不与房间/走廊重叠、四边至少 1 道门、区域+走廊+过渡带覆盖 ≥99.5%、`|Yaw − base| ≤ 6°`。

### WP4 区域内生成（拆 4a/4b/4c/4d；`FloorGenerator.SplitNode` 退役）

WP4 不能一次切换：几何、门、走廊切段三件事任何一件没跟上，审计就会挂。所以 **4a–4c 全部纯新增、开关关闭**（`FloorSpec.ZoneDriven = false` 时走旧路径，输出逐字节不变），4d 才打开开关、调审计、删旧路径。

**4a `LevelGen/ZoneFill.cs`（开关关闭）** — 输入 `plan.ZoneRegions`（已被 `ZoneConnect.Carve` 扣掉边界走廊），输出追加到 `plan.Rooms` / `plan.Corridors`；区域内全部在**局部坐标系**（旋转 −`Zone.Yaw`）里算，落盘前转回世界系：

1. 地标：`HasLandmark` 时按 `LandmarkKind` 出大厅（ServerHall 24×36 / Workshop 20×40 / ColdRoom 18×24 / LoadingDock 16×32 / Atrium 18–28 方 / Lobby 12×20），沿相邻边界走廊长边以内侧 2m 步长滑动放置，要求 ≥95% 面积落在本区域内；放好从 Pieces 里减掉（复用 `ZoneConnect` 的凸减凸）；短边 > 20 加 3.6m 环廊 `Role = LandmarkRing`，环廊开口朝那条边界走廊；登记 `plan.Landmarks`
2. 区内走廊：`Grammar.CorridorSpacing > 0` 时，在局部轴向上每隔 `Spacing` 一条宽 `Width`（区域面积 > 1500 → 3.6，否则 2.7）的带，带长 = 该区域局部 bbox 跨度；每条带 `ClipConvex` 到每个凸块，得到若干共线 `Corridor`（`Dir`/`Width`/`Role = ZoneMain|ZoneSub`/`Length` = 带长），两端必须真落在区域边界上（否则整条丢）；`Spacing == 0`（span / hall）不出区内走廊
3. 叶子：把凸块沿带边线切出来（仍是凸的），再沿垂直轴递归切到 `[MinRoomArea, MaxRoomArea]`（stopP 表按 Grammar 面积档），每次 `SplitByLine`，全程保持凸。**分裂守下限**：候选切位（0.75m 步长扫 [0.25, 0.75]）必须让两侧面积都 ≥ 56㎡ 且短边都 ≥ 2.6m，取面积比最接近 1 的那个；所有切位都不合法就停（允许叶子超过 Grammar Max，最多 2×Max），不许切出小房再靠兜底降级。房间尺度验收线：所有 `Normal` 房 ≥56㎡、12 seed 汇总中位 ≥90、单层中位 ≥65。**停切阈值按语法分档** `HeadroomFor(Max)×Max`：Max≤110 → 1.2、110<Max≤200 → 1.7、否则 1.5（纯"切到 ≤Max"只会得到 `(Max/2, Max]` 的单峰分布，b2/b3 两档永远空着）。实测 12 seed：中位 121.7，直方图 45.3 / 41.2 / 11.0 / 2.6 %，单层中位 83.8–146.3。**`RoomType.Riser` 是占位服务间**（窄条并不掉时的出口，不可住），4c/4d 的门、连通、ROI、房间尺度统计都必须显式跳过它。**房间形状口径（cal4 起）**：`shortSide = PolyGeom.InscribedWidth(outline)`（在轮廓内采样求最大内切圆直径，`2 × max DistanceToEdge`），`longSide = FitOrientedRect` 的长边；`shortSide ≥ MinRoomShortSideFor(area)`、`longSide ≤ 30m`、`longSide / shortSide ≤ 3.0`。斜区边缘被切出来的楔形房靠"内切宽度"通过（外接矩形长宽比天然超标），真正的 40×3 窄板房仍判不过、降级 Riser。
4. 房间：`Room.Outline` = 叶子多边形，`Rect` = AABB，`Yaw` = 区域 `Yaw`（被斜切的叶用 `FitOrientedRect.Dir`）；面积 < `MinRoomArea` 的并入相邻叶（长边对齐优先）——**不许再"取最大块丢弃其余"**，`AddRoomClipped` 那条路径 4d 之后不应再被走到
5. 每条区内走廊至少与一条边界走廊 / 环廊共享 ≥2m 边（`FindSharedEdge`），否则整条并入邻叶，不允许孤岛走廊
6. 房间不重叠、全部落在本区域 Pieces 内、区域覆盖率 ≥95%（新测试）；**碎片**：宽度 < 2.5m 或面积 < 20㎡ 的凸块先尝试并入同区相邻块，并不掉就整块跳过填充（不计入覆盖率分母之外，合计 ≤ 区域 1%）。WP3c 实测 `minWidth` 仍有 0.6–1.8m 的让边残条，这里是它们的出口。

**4b `LevelGen/CorridorSlicer.cs`（开关关闭）** — `CorridorBreaks` 的 `Dir` 版：沿 `Dir` 每 28m 一个 3m 门斗，横墙门按**站号**奇偶交替到 `±带宽 × 0.25`（不再用 seed 奇偶）；门斗 / 横墙 = `OrientedRect`；老式矩形走廊仍走原 `CorridorBreaks`（两个入口按 `Role` 分流）。**门斗拆成两块 1.5m**（不是一整块 3m）：3D 墙体由每个 `Corridor.Outline` 的边推出，一整块的中线没有边就没有墙，偏侧门会变成看不见的洞；拆两块后中线成为真实共用边，横墙门才有墙可开。`CorridorRole` 末尾追加 `None` 作为"老式轴对齐走廊"的哨兵。**4d 接入坑**：`NormalizeSpaceFrames()` 会把所有走廊写成 `ZoneMain/ZoneSub`，所以切换开关时必须**先**给老式矩形走廊显式打 `None` 再调 `Slice`，否则 slicer 会连旧走廊一起切、旧平面逐字节变化。
**4c `LevelGen/PolyDoorPolicy.cs`（纯新增，开关关闭）** — 多边形平面的门策略，入口 `Apply(FloorPlan plan, FloorSpec spec, System.Random rng)`；`RoomDoorPolicy` 保持不动（老路径），4d 才按 `FloorSpec.ZoneDriven` 分流。

- **候选边**：遍历房间 `Outline` 的每条边，找与走廊/其它房间的边**共线且重叠 ≥0.9m** 的区间（方向 `|cross| ≤ 1e-3`、两端点垂距 ≤ 0.05），得到 `{邻接对象, 共享段起止, 房间边外法线 n, 区段长度}`。同一对空间可能给出多条候选，按共享段长度降序。
- **门位**：沿共享段的切向坐标 t 选位，规则沿用旧 `RoomDoorPolicy`：距房间角点 ∈ `[0.15, 0.5] ∪ [0.9, 1.2]`（从门边算）、门宽 `clamp(shared*0.45, 0.9, 1.9)` 默认 1.1、同一边上两门间距 ≥ `w+0.20`。门中心落在房间边内侧 0.05m，`Door.Normal = n`，`Door.Side` 取最接近的轴（`|n.x|>|n.y|` → East/West，否则 North/South；斜门只作 3D 占位，WP6 用 `Normal` 真定位）。
- **数量**：`area ≥ 100 → 3`，否则 `2`；`area > 400` 且两条长边都有候选时，两扇必须落在长边两端各 1.2m 内。**不同面**判据 `|dot(n1,n2)| < 0.5`（≥60° 才算不同面）；对面两门错位 ≥ 1.10（沿共享轴投影差）。
- **第二/第三扇门的选择顺序**（区域内凸叶常常只有一条走廊临街）：①另一条走廊（`CorridorIndex` 不同）；②邻接房间里"已经能通到走廊"的那间（BFS 层数 ≤1，房对房门，`OtherRoom` 记录）；③任意邻接房间（后续连通补）；**禁止**两扇门开向同一目标。邻接图与层数在 `Apply` 开头一次性算好。
- **孤立凸叶**（既无走廊临街、又无 ≥0.9m 邻接段）：按 `NeedsConnector` 造一条 `OrientedRect` 喉道（宽 `w+0.30`，长 = 两轮廓最近距离，端点各自贴轮廓）插进 `plan.Corridors`（`Role = ZoneSub`，`Main=false`），门开在喉道两端；禁止降级成"单门房"。喉道不得压核心筒/楼梯/其它房间。
- **Riser**：`RoomType.Riser` 一律 `HasDoor=false`、不加门、不参与邻接图与"无门房"统计。
- **数据**：`plan.Rooms[i].Door/ExtraDoors`、`plan.LoopDoors`（房对房门）、`Room.CorridorIndex/DoorToCorridor` 同步维护；`Door.Corridor/OtherRoom` 指向真实下标。
- **审计口径**：`LevelAudit.DoorTargetValid` 从"距 Rect ≤3m"改"门外点距目标 `Outline` ≤0.6m 且落在目标内"；`AuditRooms` 跳过 `Riser`。
- **测试** `ZoneDoorTests.cs`（seed 1/7/42）：①每个 Normal 房 ≥2 门且 ≥2 个不同面 ②门在房间边界上（距轮廓 ≤0.05）且法线朝外 ③门宽 ∈ [0.9, 1.9] ④角距合规 ⑤对面门错位 ≥1.10 ⑥`>400㎡` 三扇门 ⑦Riser 零门 ⑧门的目标可解析（沿 `Normal` 0.2m 处落在声明目标内）⑨确定性 ⑩**没有单路线 Normal 房**：每房至少两个不同的门目标，且至少一个目标属于走廊网络（BFS 可达）。
- **验收**：`ZoneDriven=false` 时 `Apply` 不被调用，旧 6 图 SHA256 全等；新增测试全过；既有 502 条全过。
**4e 3D 白盒预览（多边形墙，纯新增）** — 在动 `CollectWallBoxes`（轴对齐线字典）之前，先给白盒一条独立的发墙路径，好让区域化平面**尽早进游戏看**：

- `FloorGeometry.CollectPolyWallBoxes(FloorPlan plan, List<BoxSpec> boxes)`：对每个 `Room`/`Corridor` 的 `Outline` 逐边发盒 —— `yaw = atan2(-(b.y-a.y), b.x-a.x)`、`Size = (边长, 层高, WallBodyThickness)`、中心 = 边中点；每条边按落在其上的门（门心距边线 ≤0.05、沿向区间内）把 `[0,L]` 切成若干段，门洞上方补门楣（2.10m 到吊顶）；`Riser` 只发外墙、不发门。
- **共享边去重**：两个空间共用一条边时只发一次（键 = 量化到 1cm 的中点 + yaw + 长度）；门洞按"该边两侧所有门"取并集切。
- `FloorGeometry.Build(plan, …)` 增加 `bool polyWalls`（或读 `plan.Spec.ZoneDriven`）：为真走 `CollectPolyWallBoxes`，并跳过 `AddEdges/AddEdgesSkippingFake`；`CollectVoidBoxes` 同时改为按 `Outline` 光栅化（否则斜房间的墙外会砖死）。
- 测试：合成平面（一个矩形房 + 一个 45° 房 + 一条斜廊）断言盒数、无两盒共面重叠、每个门洞上方有门楣、共享边只发一次。
- 验收：`ZoneDriven=false` 时一行不变（旧 6 图 + `tower-plan-f3.png` 字节全等）；`ZoneDriven=true` 时能出 `TowerTest` 白盒截图。

**4d 切换 + 调审计** — `FloorSpec.ZoneDriven = true`：`FloorGenerator.Build` 在 `AddColumns` 之后走 `ZonePartition.Split` → `ZoneConnect.Carve` → `ZoneFill.Fill`，跳过 `AddZones / SplitNode / EmitCorridorBand`；`FloorValidator:52` 改 `StampSpace`；重生成 `audit-seeds-1-20.txt`（单独 commit）；目标 `OverlongCorridors = 0`、`MissingSideExits = 0`、`DeadEndCorridors = 0`、`RoomScale` 达标、非矩形率 ≥50%，并把 `plan.Zones` 四象限、`ZoneOrder`、`SplitNode`、`CorridorWidth(parent)` 一并删掉。**4d 允许改的旧断言**（必须在 commit message 里逐条写明原因）：`Rooms_NeverOverlapEachOther` / `Rooms_NeverOverlapCorridorsCoreOrStairs` / `Generator_FillsMostOfTheFloorWithRooms` 三条目前用 `Rect.Overlaps`（AABB）——旋转房间的 AABB 必然互相压，要换成多边形口径（`PolyGeom.IntersectConvex` 面积 ≤1e-3）；`LevelAudit` 里 `DoorTargetValid` 的"距 Rect ≤3m"同样改 Outline 距离。**不许**借 4d 把规则类断言放宽（角距 / 对门错位 / 双面门 / 中位面积 / 覆盖率下限）。

`ZoneStopPBias` / `ZoneMinAreaScale` 那套按 Theme 的系数在 4a 删掉（面积区间已在 `FloorGrammar` 里）。`SlicePlanner` / `ExtractionPlan` 里用 `Rect` 的地方这一期不改，AABB 近似可接受。

**4d-2 白盒进游戏**：`FloorSpec.ZoneDriven = true` 时 `TowerRuntime.Initialize` 走区域管线；`FloorGeometry.UsePolyWalls = true`（`PolyWallBuilder` 已交付 4e-1，旧 `CollectWallBoxes` 保留为开关关闭路径）；`CollectVoidBoxes` 的多边形分支（4e-2 已交付）同时打开。验收：`TowerTest` 四层白盒截图能看出斜墙、房间格、走廊带；`ZoneDriven=false` 时旧 6 图与 `tower-plan-f3.png` 字节不变。

### WP4 下游 `Room.Rect` 消费者清单（4d-2 必改，2026-11-29 grep）

区域方案的房间是旋转多边形，`Rect` 只是 AABB。以下点位一律改成"点测试走 `Outline`、粗筛走 `Rect`"，并用 `plan.Spec.ZoneDriven` 分流，保证旧路径字节不变：

- `FloorTypes.cs:267-268` `RoomShape.Blocked(room.Rect, room.Cuts, p)` → 新增 `Contains(Room, p)`：有 `Outline` 用 `PolyGeom.Contains`，否则走旧 Rect + Cuts
- `LevelAudit.cs:133/134`（视线采样）、`:348-351`（房间标签）、`:722`（房间中心）同上
- `FloorGeometry.cs:275` `FloorEnvelope.ClipRect(plan.Envelope, room.Rect)` 出地板多边形、`:279/:299` 板/踢脚 → 有 `Outline` 时直接用 `Outline`（AABB 裁出来的地板会溢出到邻房）
- `FloorGeometry.cs:1123` `RoomShape.CutWall(room.Rect, cut, …)` 只对旧路径的切角生效，区域方案房间没有 `Cuts`
- `FacilityGrammar.cs:430/479/518` 家具内缩与落位 → `Outline` 内缩用 `DistanceToEdge ≥ 0.15`，落位判 `Contains(Outline)`
- `ExtractionPlan.cs:339` 候选按 `room.Rect.Center` 且 `AreaOf(room) ≥ 60` → 中心改 `PolyGeom.Centroid(Outline)`，`AreaOf` 已按 Outline（`FloorTypes.cs:276`）
- `CorridorSlicer.cs:424/483` 与房间相交判定 → 用 `PolyGeom.IntersectConvex` 面积（AABB 相交会把斜房误判成挡路）
- `RoomDoorPolicy` 整体退役（4c 接管），不再需要改

### WP4 小区域与服务房（cal6 后新发现，接 4a/4d 之间）

cal6 实测：seed1 的 z4（1644㎡ gallery）只剩 1 间 Normal 房 + 10 Riser + 7 Storage —— 主街 13.6% + 带网切掉一层后，剩余形状几乎全是楔形。这不是"参数没调好"，是**小区被主街+带网同时吃掉的必然结果**。规则：

1. **区域面积 < 2600㎡**：不出主街（`MainSegments = 0`），只出 1–2 条 `CorridorWidth` 带；带宽取 2.7，不再 4.8。
2. **区域面积 < 1800㎡**：只出 1 条带，且带必须贴着该区最长的那条共享边（就近接到边界走廊）。
3. **服务区判定**：填充后若该区 `Normal` 房面积 / 区域面积 < 0.40，整区按服务区处理 —— `Zone.Theme` 改成 `Utilities` 或 `Infrastructure`（地面/墙裙/光温跟着换），语法改 `gallery` 或 `cubicle`，允许 Storage 占比高；但**必须保留 ≥1 条与边界走廊连通的区内走廊**，且 `Normal` 房 ≥1 间（值班室/控制室）。
4. **禁止**：整区 0 间 Normal 房且没有区内走廊；整区 Normal 房面积占比 < 10% 却不改主题（宁可标成服务区，也不要假装是办公区）。
5. 新增测试 `SmallZonesStayUsable`（seed 1/7/42：每个 < 2600㎡ 的区 ≥1 间 Normal 房，且 `Normal` 面积占比 ≥ 0.25 或主题属于服务类，两者其一成立）。

**栅格与审计口径（WP4 必须一起做，否则审计会说谎）**：`FloorValidator.BuildGrid` 里房间那一格（WP2b 留的 `:52` `Stamp(g, r.Rect, inflate)`）改成 `StampSpace(g, r.Rect, r.Outline, inflate)` —— 旋转房间的 AABB 比真实面积大，会把不可走的地方算成可走、把连通性算乐观。只有真矩形（`IsRectOutline`）走 `Stamp` 快路径。`game/Assets/tests/EditMode/Fixtures/audit-seeds-1-20.txt` 在 WP4 里**重生成**，且单独一个 commit（`生成器(WP4): 重生成审计 fixture（区域填充后的新基线）`），好让重写前后的 diff 能分开看。

验收（按包）：**4a/4b/4c** 各自新增测试全过 + 既有 327 条全过 + 旧 6 张平面图 SHA256 全等（开关关闭，输出不变）；**4d** 20 seed 非矩形率 ≥ 50%、`RoomScaleTests` / `FloorGeneratorTests`（不重叠 / 不出界 / 填满）全过、`OverlongCorridors = 0` / `MissingSideExits = 0` / `DeadEndCorridors = 0`、每条区内走廊至少一端接边界走廊（新测试）、`AddCornerCuts` 仍停用、出 2 seed 的 `plan-N.png` 与 `plan-N-zones.png` 供人工判图。

### WP5 门 + 走廊段（`RoomDoorPolicy` / `CorridorBreaks`）

- `RoomDoorPolicy.BuildCandidates`：从"4 向 Rect 邻接"改为"共享边邻接"——对每对 (room, corridor|room) 调 `FindSharedEdge`，门中心在共享边上按角部规则放（角距 ∈ [0.15, 0.5] ∪ [0.9, 1.2] 沿边切向）。`Door.Normal` = 共享边法向。`Place` / `StaggerOpposite` / `MeetsPolicy` 在切向坐标下原样复用——**角距、错位 ≥ 1.10、双面门、大厅端部规则一个都不改**。`NeedsConnector` 喉道改 `OrientedRect`。
- 区内走廊 ↔ 边界走廊 / 环廊：共享边 ≥ 2m 处开 3.0m `CorridorOpenings`（无门，平接）。
- `CorridorBreaks`：沿 `Dir` 每 28m 切段 + 3m 门斗，门斗 = `OrientedRect`。**`AddCrossDoor` 的 `(FloorToInt(line/3) + FloorToInt(across)) & 1` 取侧规则整段删掉**，改为"横墙门沿切向按站号奇偶交替 ±(带宽 × 0.25)"——无 seed 补丁，靠 WP2 审计回归验证。
- `AddHallBreaks` / `AddDoorScreens`：保留，但只在该房间审计报违规时触发。

验收：`SingleDoorTests` / `SightlineTests` / `LoopInjectorTests` / `ExtractionSpreadTests` / `LevelAuditTests` 全过；`OverlongCorridors` = 0；环路数 ≥ 区域数（新测试）。

### WP6 几何生成 + 清理（`FloorGeometry` / `FloorChunkPlan` / 删补丁）

- `FloorGeometry.CollectWallBoxes`：房间按 `Outline` 每条边发 `BoxSpec`（yaw = atan2）——复用 `CollectShellBoxes` 对外廓的做法。墙线 horizontal/vertical 字典改"共线分组"（方向 + 偏移聚类，tol 0.05），保住合并和 `CutDoor` 门楣。`CollectVoidBoxes` 用 `Outline` 栅格化。
- `FloorChunkPlan.Clip`：已支持带 yaw 的 `BoxSpec`，验证即可。
- 清理评估（每项独立提交，删了必须 220 全过）：`CorridorBreaks` 奇偶规则（WP5 已删）、`AddCornerCuts` 死代码、`FloorGenerator.SplitNode` / `CorridorWidth(parent)` / `AddZones` 四象限 / `ZoneOrder`、`FillWallSlivers`、`LoopInjector`（改成下限检查）、`AddHallBreaks` / `AddDoorScreens`（看审计还报不报）。

验收：`WallLayoutTests` / `ChunkStreamingTests` / `MeshWindingTests` / `FloorCoverageTests` 过；`TowerCapture` 出 4 层图；220 全过；**性能**：单层生成 ≤ 现状 × 1.5，`SightlineAudit` ≤ 现状 × 2。

## 4. 每包验收流程

0. **编译门（先于一切）**：跑测试前确认测试日志里没有 `error CS`；XML 的 `total` 必须等于"基线 + 本包新增测试数"，否则说明用了旧程序集（Unity 在编译失败时会继续用缓存的 DLL，测试照样全绿）。我复跑时也一样查这两条。
1. 工人自测：全量 EditMode（`Tuanjie.exe -batchmode -projectPath game -runTests -testPlatform EditMode -testResults <绝对路径> -logFile <路径>`，不带 `-quit`，约 10 分钟），报 XML 的 `testcasecount` / `result`
2. 架构验收（我）：读 diff；重跑 EditMode；`FloorLab` 出 seed 1 / 7 / 42 三张平面图；跑 20 seed 的 `LevelAudit` + `SightlineAudit` + `RoomScale` + 非矩形率统计
3. **打回标准**：任一规则类测试挂；任一审计退化；非矩形率不达标；区域图不连通 / 有死胡同区域；用了 `UnityEngine.Random`；动了 §5 禁区；改了 fixture
4. 提交风格沿用：`生成器(WPx): ...`

## 5. 禁区

- 不引入外部依赖（C# 只用 Unity 数学 + 标准库；`LevelGen` 一律 `UnityEngine.Vector2`，不用 `System.Numerics`）
- 不删 `FloorEnvelope` 多边形管线
- `AddCornerCuts` 保持停用（用户 2026-11-26 否决）
- 第一期不动切片 / 楼梯 / 撤离逻辑
- 不用 `UnityEngine.Random`
- 改完 `.cs` 必须 touch，否则 Unity 跑旧 DLL
- **不要手写 `.meta`**：新建 `.cs` 后让 Unity 自己生成；GUID 必须是 32 位十六进制。工人手写 56 字符 base64 GUID 导致 `ZoneAxonRender.cs` 被 Unity 判为非法资产、`-executeMethod` 报 `class ... could not be found`（2026-11-29 已批量修正 40 个）
- 中文 Markdown 不用 PowerShell 改写

## 6. 风险

| 风险 | 对策 |
|---|---|
| 凹多边形裁剪 | 第一期只裁凸 `Pieces` 取最大块；`Zone.Outline` 允许非凸只是数据 |
| 区域被切得太碎 / 太扁 | MinZoneArea 1800、长宽比 ≤ 3.5、面积最大者优先切；N 目标 5–9 |
| 核心筒 / 楼梯骑在切线上 | 含 keepOut 中心的那半必须整个包含它，否则重试 |
| 边界走廊在交汇处重叠 | 端部外延 w/2 搭接，重叠区是路口，`LevelAudit` 的 run 合并口径要跟上 |
| 斜墙与门楣 / 墙体合并 | `FloorGeometry` 线字典改共线聚类，WP6 最大工作量；先做 `WallLayoutTests` fixture |
| `DoorSide` 老消费者 | `Side` 保留一版（填最近轴） |
| 性能 | `FindSharedEdge` O(n²) 对 ≈ 4.5k 对，可接受；`SightlineAudit` 盒子数约 ×4 |
| 工人模型能力 | WP1 / WP3 / WP6 几何重，再切子包 |

## 7. 第一期之后的 backlog

**WP3d 主题分布（WP4 之后做）**：现在同层次主题上限 2、主主题只受"累计 ≥60% 面积"约束，结果 seed 7 出现 Office 占 4/9 块、seed 1 出现 Storage×2 —— 楼层读起来还是"一大片同主题 + 补丁"。改法：`RaidThemePlan.PaletteSize` 3→4（整局 16 槽 / 12 主题，账仍然平），`Assemble` 里每种非主主题上限 2→3、主主题块数上限 3，主主题覆盖降到 ≥45%，并要求主主题块互不相邻（相邻同色只在"同主题不同语法"时允许）。

切片做实（封死区渲染 + 带形 L / U / 双叶 + 楼梯放进开放区）→ 设施语法反过来塑形普通房间 → 地标大厅层高 / 光色 / 声音 → Boss 层。

**切片与区域平面不兼容（4d-1 实测，2026-11-29）**：现在的横带切片是"带宽 200×22、占比 21–28%"，它假设楼板是矩形块；区域平面是 5–9 块多边形，横带会把每个区切成两半，并且 `ReseatSpawnZones` 之后免费撤离点的"离对端出生区 ≥80m 可步行"在带宽 ~37m 的带里无解（seed 7 的 F4 全层最远步行只有 76m）。所以 4d-1 在 zoneDriven 下临时关掉了 `ReseatSpawnZones`（保留四角出生区），整局管线能否跑通要按 seed 实测。正解属于"切片做实"，形态应当是：**每层选 2–3 个完整区域 + 全部过渡带作为开放集**（区域本身就是天然的"楼板切片单元"），封死区 = 未选中的区域，开放面积占比按被选区域的面积累加算，出生区放在被选区域的角落、撤离点放在另一端的被选区域。这样 80m 预算按区域尺度而不是带宽尺度算，也顺便解决了"开放带永远横贯 200m"的老问题。
