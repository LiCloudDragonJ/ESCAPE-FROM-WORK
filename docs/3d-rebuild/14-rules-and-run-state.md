# 14 · 规则层与对局规则（Rules / RunState）工作包

状态：**v2，R1 / R2 已完成并提交（2026-11-29）**  日期：2026-11-28 起  前置：00 §硬核度、01 §3/§10/§13、03 M2/M3、06 §2.3/§4.2/§8、07 §6/§9、11
分工：构思 = GLM（本文）｜开工 = **DeepSeek**｜验收 = **Kimi K3.1 Pro**（§7）｜返工 = GLM
并行约束（已解除）：开工时另一会话正在 `LevelGen/` 做 13 号骨架重构（WP4 `ZoneFill` / `CorridorSlicer`）。本包**零接触生成器**，禁区见 §3.4；那批 WP4 改动已在 `b00920b` 一并入库。

---

## 0. 为什么做这个

1. 01 技术方案 §3 规划了 Rules 层（纯 C#：`DamageModel` / `Ballistics` / `GridInventory` / `LootRoller` / `RunState`），§13 规划了它们的 EditMode 测试。**至今一行都没有，连 `EscapeFromWork.Rules` asmdef 都没建。** M2 战斗、M3 搜打撤全压在它上面。
2. 生成器主线被另一会话占着。Rules 层全是新文件：不碰 `LevelGen/`、不碰场景、不碰 Editor 工具，EditMode 可以客观验收——是当前唯一能完全并行的主线。
3. T3 四层叠放已打通（`TowerRuntime`），但玩家进楼以后"没事可做"：没有时间、没有血、没有撤离。本包 R2 把 `RunState` 接到 `TowerRuntime`，让 `TowerTest` 场景第一次有"一局"：30 分钟倒计时、受伤/倒地/自救、拉闸、读条撤离、结算。

---

## 1. 目标 / 非目标

**目标 · WP-R1 规则层（必做，纯 C# + EditMode）**
- 新建 `Scripts/Rules/` + `EscapeFromWork.Rules` asmdef（`noEngineReferences: true`，编译期禁止 `UnityEngine`）
- 六个模块各自独立、全部可单测：`DamageModel`、`Ballistics`、`VitalsModel`、`ItemDb + GridInventory`、`LootRoller`、`RunState`
- 所有拍板规则（§2）都有对应测试；所有未定数值都是**集中标注的占位值**，不在逻辑里写死
- 既有 EditMode 测试一个不挂、数量不变

**目标 · WP-R2 对局接入（R1 全绿后再做，Gameplay/UI 适配）**
- `TowerTest` 场景按 Play 即有一局：HUD 倒计时 / 阶段 / 血甲 / 状态 / 读条 / 广播；调试键能走通"受伤 → 倒地 → 自救 / 流血死"、"拉闸 → 近层点可用"、"站进撤离点 → 读条 → 撤离成功"
- 对既有文件的改动总量 **≤ 40 行**（§5 R2 列了逐文件上限），`-towerCapture` 截图路径**像素不变**（HUD 与调试键在 capture / batchmode 下关闭）

**非目标（本包不做，也不要"顺手"做）**
- TTK / 物价 / 武器清单的**定稿数值**（06 §8.3 待定，本包只给矩阵结构与占位值）
- 仓库 / 存档 / 死亡结算界面（M3 后续；见 §9）
- 敌人 AI、命中区碰撞体、枪械伤害接到 `HitscanWeapon` 的射线上（M2 后续）
- 电梯召唤等待（`TowerRuntime` 的 E/Q 仍即时切层）、Boss、地图迷雾 / MapHud（T4，要改 `FloorTypes.cs`，属生成器冲突区）
- 不引入任何包 / 外部依赖；不改 LevelGen 任何类型；不 commit / push

---

## 2. 口径来源（只引用已拍板的；本包不发明规则）

| 规则 | 口径 | 来源 |
|---|---|---|
| 单局时长 | 30 分钟；最后 2 分钟"关闭"阶段 | 06 D4、§2.3 |
| 阶段时间轴（已过分钟） | 0–5 进楼 / 5–15 中段搜刮 / 15–22 选择 / 22–28 撤离窗口 / 28–30 关闭 | 06 §2.3 |
| 最后 3 分钟 | 每个出生端各关 1 个免费点，仍保 ≥3 个可用；广播 | 06 §8.4 #7；`ExtractionPlan.FinalClosureMinutes = 3`、`FinalClosureIds` 已算好 |
| 每端撤离 | 每端 4 个：近层 2 个需拉闸 + 远层 2 个免费；两端互不通用 | 06 §8.4 #5 |
| 读条 | 20–30s，按类型：消防梯 20 / 货梯 25 / 擦窗机 25 / 索降 30；被打断只取消重来，不算失败 | 06 §4.2；`ExtractionPoint.ChannelSeconds` 已按类型填好 |
| 拉闸 | 2 个闸点房（一在 F2 一在 F3），各控制一个出生端的近层 2 点；拉下即激活 + 全楼广播；拉闸房永久可见 | 06 §8.4 #10 |
| 揭示 | 本端远层免费点到层即标出；本端近层点拉闸后才揭示；对端免费点不显示；对端拉闸点显示但不可用 | 06 §8.2 #14、§4.2 |
| 电梯卡 | 全局 2 张、各 1 次；召唤 5–10s + 广播 | 06 §8.4 #9 |
| 队伍 | 1–4 人；允许单排 | 06 §8.4 #2、§8.2 #8 |
| 倒地 | 60s 流血；可爬行、不可开枪；队友救援 5s 可打断，救起 40% 血；单排 1 支自救针；全队倒地 = 灭队 | 06 §8.4 #14 |
| TTK | 由护甲等级 × 子弹等级矩阵决定；**数值 M2 实测后定** | 06 §8.1 #3 |
| 硬核度 | 部位伤害、护甲耐久、网格背包、负重、真实弹道；不做骨折 / 手术 / 藏身处 | 00-decisions §硬核度 |
| 背包 | 10×6 网格 + 负重 | 03 M3 |
| 掉落档位 | 五档 T0–T4，掉落占比 60 / 25 / 10 / 4 / 1%；按容器类型分表；单件价值以配装成本 C 为单位 | 03-balance §2.1（**建议值 → 本包作占位**） |
| 输入抽象 | Rules 层命令化（MoveCommand / FireCommand / InteractCommand），便于联机重放 | 01 §10（本包只做"规则可脱离场景跑"，命令化留 backlog） |

---

## 3. 硬约束

### 3.1 Rules 层（`EscapeFromWork.Rules`）
- **不引用 UnityEngine**：asmdef `"noEngineReferences": true`；代码里不允许出现 `using UnityEngine`、`Mathf`、`Vector2`、`Debug.Log`、`ScriptableObject`。只用 `System.*`（`System.Random`、`System.Collections.Generic`、`System.Action`）。
- **不依赖上层**：不引用 Core / Data / LevelGen / Gameplay / UI / AI。需要生成器数据时由 Gameplay 适配器把 `RaidPlan` **翻译**成 Rules 的描述结构（§5 R2.1），Rules 里连 `Vector2` 坐标都没有。
- **确定性**：所有随机只走 `System.Random`，且 `Random` 实例**由构造函数注入**，Rules 内部不许 `new System.Random()`、不许 `UnityEngine.Random`、不许 `DateTime.Now` / `Stopwatch` 影响结果。
- **Tick 路径零分配**：`RunState.Tick` / `VitalsModel.Tick` / `GridInventory` 的增删查里不许 `new`、LINQ、lambda、`foreach` 遍历接口类型（`IReadOnlyList<T>` 的 foreach 会装箱枚举器——用 `for` 索引）。
- **数值集中在 Tuning**：每个模块一个 `XxxTuning`（静态类或可实例化对象），字段带 `// 占位：M2/M3 实测后改` 注释；逻辑代码里不出现魔法数。待定项（TTK、物价、武器清单）在 Tuning 里给**一组自洽的占位值**即可，不许多给备选方案。
- **命名空间** `EscapeFromWork.Rules`；代码风格对齐现有：块状 `namespace { }`、Allman 大括号、4 空格、私有字段 `_camelCase`、每个 public 类型/方法一句中文 XML doc（参考 `Gameplay/Player/PlayerMath.cs`）。
- 事件用 `event System.Action<RaidEvent>`（无订阅者时 raise 不分配），同时保留有界的事件日志 `List<RaidEvent>`（上限 64，超出移除最旧）。

### 3.2 测试
- 新 EditMode 测试放 `game/Assets/tests/EditMode/Rules/`（新建子目录，asmdef 递归生效），命名空间沿用 `EscapeFromWork.Tests`，NUnit 3 `Assert.That` 风格（参考 `tests/EditMode/PlayerMathTests.cs`）。
- 允许改的既有测试文件**只有两个 asmdef**：`tests/EditMode/EscapeFromWork.Tests.EditMode.asmdef` 加 `"EscapeFromWork.Rules"` 引用；R2 时 `tests/PlayMode/EscapeFromWork.Tests.PlayMode.asmdef` 加 `"EscapeFromWork.Rules"` 与 `"EscapeFromWork.LevelGen"`。
- 不许改任何既有测试 `.cs`（它们是生成器会话的回归基线，`AuditRegressionTests` 的 seed 1..20 须逐字节不变）。

### 3.3 工作纪律（DeepSeek）
- **git 只读**：只允许 `git status` / `git diff` / `git log`。**禁止** `add` / `commit` / `stash` / `checkout --` / `reset` / `clean` / `restore` / `switch` / `merge`——另一会话有未提交改动，任何写操作都可能毁掉它。
- **开工先快照**：`git status --porcelain` 和 `git diff --stat` 各存一份到 `build/` 之外的临时文件（如 `%TEMP%\efw-rules-baseline.txt`），收工时对比：禁区文件的 diff 行数必须与快照一致。
- **编辑器协调**：同一工程同时只能开一个 `Tuanjie.exe`。每次起 batchmode 前先 `Get-Process Tuanjie -ErrorAction SilentlyContinue`；有进程就每 60s 重查，最多等 20 分钟；仍在跑就**停下来向用户报告**，绝不 kill。
- 改完 `.cs` 要 `touch`（Unity 否则可能跑旧 DLL）；编译门先于一切（§6 步骤 0）。
- 中文 Markdown 只用 edit 工具按行改，**不用 PowerShell 改写**（`Get-Content -Raw` + `Set-Content` 会把 UTF-8 存成乱码）。
- 编辑器跑完后 `git status` 可能多出 URP Renderer / ShaderGraphSettings / `.mat` 的行尾改写，这是团结的已知行为：**不要自行还原、不要提交**，收工报告里列出即可。
- 不 commit / 不 push。提交由用户或 GLM 在验收后按 `规则(R1): ...` / `运行时(R2): ...` 风格处理。

### 3.4 禁区（2026-11-28 22:49 `git status` 实证，另一会话所有）
- 整个 `game/Assets/_Project/Scripts/LevelGen/`（含 `FloorTypes.cs`、`GrammarLibrary.cs`、`CorridorSlicer.cs`、`ZoneFill.cs`）
- `game/Assets/_Project/Scripts/Editor/` 全部（含 `Tools/SurveyCapture.cs`、`TowerCapture.cs`、`TowerSetup.cs`）
- `tests/EditMode/` 与 `tests/PlayMode/` 下所有既有 `.cs`（含 `CorridorSlicerTests.cs`、`ZoneFillTests.cs`、`ZoneFillRoomScaleTests.cs`）
- `docs/3d-rebuild/13-structure-first-spec.md`，以及 00/01/03/06/07/11 等既有文档（本包只新建本文 14 号；实现现状写回本文 §8）
- `game/Assets/` 下所有场景、材质、`Data/`、`Resources/`、`ProjectSettings/`、`Packages/`
- 原则：不在 §4 清单里的文件一律不碰。

---

## 4. 文件落位（允许新建 / 修改的全部清单）

**WP-R1 新建**
```
game/Assets/_Project/Scripts/Rules/EscapeFromWork.Rules.asmdef
game/Assets/_Project/Scripts/Rules/DamageTuning.cs
game/Assets/_Project/Scripts/Rules/DamageModel.cs
game/Assets/_Project/Scripts/Rules/Ballistics.cs
game/Assets/_Project/Scripts/Rules/VitalsModel.cs
game/Assets/_Project/Scripts/Rules/ItemDb.cs
game/Assets/_Project/Scripts/Rules/GridInventory.cs
game/Assets/_Project/Scripts/Rules/LootTuning.cs
game/Assets/_Project/Scripts/Rules/LootRoller.cs
game/Assets/_Project/Scripts/Rules/RunState.cs        （含 RaidClock / TeamMember / 描述结构 / RaidEvent，可拆 RaidEvents.cs）
game/Assets/tests/EditMode/Rules/DamageModelTests.cs
game/Assets/tests/EditMode/Rules/BallisticsTests.cs
game/Assets/tests/EditMode/Rules/VitalsModelTests.cs
game/Assets/tests/EditMode/Rules/GridInventoryTests.cs
game/Assets/tests/EditMode/Rules/LootRollerTests.cs
game/Assets/tests/EditMode/Rules/RunStateTests.cs
docs/3d-rebuild/14-rules-and-run-state.md            （本文；DeepSeek 只填 §8「实现现状」）
```
**WP-R1 允许修改（仅此一项）**
```
game/Assets/tests/EditMode/EscapeFromWork.Tests.EditMode.asmdef   + "EscapeFromWork.Rules"
```
**WP-R2 新建**
```
game/Assets/_Project/Scripts/Gameplay/Raid/RaidSession.cs
game/Assets/_Project/Scripts/Gameplay/Raid/ExtractionChannel.cs
game/Assets/_Project/Scripts/Gameplay/Raid/GateSwitch.cs
game/Assets/_Project/Scripts/Gameplay/Player/PlayerVitals.cs
game/Assets/_Project/Scripts/UI/RaidHud.cs
game/Assets/tests/PlayMode/RaidSessionSmokeTests.cs
```
**WP-R2 允许修改（含逐文件改动上限；超限 = 打回）**
| 文件 | 改动 | 上限 |
|---|---|---|
| `Scripts/Gameplay/EscapeFromWork.Gameplay.asmdef` | 加 `"EscapeFromWork.Rules"` | 1 行 |
| `Scripts/UI/EscapeFromWork.UI.asmdef` | 加 `"EscapeFromWork.Rules"` | 1 行 |
| `tests/PlayMode/EscapeFromWork.Tests.PlayMode.asmdef` | 加 Rules、LevelGen 引用 | 2 行 |
| `Scripts/Gameplay/TowerRuntime.cs` | 加 `[Header("Raid rules")] public bool StartRaidSession = true;`；`Initialize` 末尾在非 `-towerCapture` 时 `AddComponent<RaidSession>()` | ≤ 15 行 |
| `Scripts/Gameplay/Weapons/HitscanWeapon.cs` | `Update` 开头：有 `PlayerVitals` 且 `!CanShoot` 则 return | ≤ 5 行 |
| `Scripts/Gameplay/Player/FirstPersonController.cs` | 加 `public bool AllowJump = true;`，跳跃判定 `&& AllowJump` | ≤ 4 行 |

---

## 5. 工作包

依赖：**R1.0 → R1.1–R1.6（可任意顺序）→ R1 全绿门 → R2.1 → R2.2/R2.3 → R2.4 → R2.5**。

### WP-R1 规则层

#### R1.0 地基
- asmdef（原文照抄）：
```json
{
  "name": "EscapeFromWork.Rules",
  "rootNamespace": "EscapeFromWork.Rules",
  "references": [],
  "includePlatforms": [],
  "excludePlatforms": [],
  "allowUnsafeCode": false,
  "overrideReferences": false,
  "precompiledReferences": [],
  "autoReferenced": true,
  "defineConstraints": [],
  "versionDefines": [],
  "noEngineReferences": true
}
```
- `Tests.EditMode.asmdef` 的 `references` 加 `"EscapeFromWork.Rules"`。
- 空目录先编译一次（§6 步骤 0），确认 asmdef 被识别、无 `error CS`。

#### R1.1 DamageModel（护甲等级 × 子弹等级矩阵）
```
enum AmmoTier   { T1, T2, T3, T4 }
enum ArmorTier  { Unarmored, Class1, Class2, Class3, Class4 }
enum HitZone    { Head, Thorax, Stomach, Arm, Leg }
struct DamagePacket { float BaseDamage; AmmoTier Ammo; HitZone Zone; }
sealed class ArmorState { ArmorTier Tier; float Durability; float MaxDurability; bool IsBroken => Durability <= 0; }
struct DamageResult { float HpDamage; float ArmorDurabilityLoss; bool Penetrated; HitZone Zone; }
```
- `DamageTuning`（全部占位）：
  - `MaxHealth = 100`
  - 部位倍率：Head 2.0 / Thorax 1.0 / Stomach 0.9 / Arm 0.6 / Leg 0.7
  - **护甲覆盖 Thorax + Stomach**（头盔、四肢护甲留 M2）；Head / Arm / Leg 不经护甲
  - 穿透概率矩阵 `Penetration[armor][ammo]`（行 = 护甲，列 = 子弹）：

    | 护甲 \ 子弹 | T1 | T2 | T3 | T4 |
    |---|---|---|---|---|
    | Unarmored | 1.00 | 1.00 | 1.00 | 1.00 |
    | Class1 | 0.80 | 0.90 | 0.95 | 1.00 |
    | Class2 | 0.55 | 0.75 | 0.90 | 0.95 |
    | Class3 | 0.30 | 0.55 | 0.75 | 0.90 |
    | Class4 | 0.15 | 0.35 | 0.60 | 0.80 |
  - 耐久修正：`effective = matrix × clamp(0.5 + 0.5 × Durability / Max, 0.5, 1)`（占位）
  - 每发护甲耐久损失 `ArmorDamagePerHit[ammo]` = T1 1.5 / T2 2.5 / T3 4 / T4 6（穿透与否都扣）
  - 被挡下时钝伤 `BluntFraction = 0.15`（HP 伤害 = 基础 × 部位倍率 × 0.15）
- `DamageResolver`：
  - `float PenetrationChance(DamagePacket p, ArmorState a)`（纯函数，无随机，HUD / 测试用；无甲或护甲不覆盖该部位时返回 1）
  - `DamageResult Resolve(DamagePacket p, ArmorState a, System.Random rng)`：roll 穿透 → 穿透：HP = 基础 × 倍率；挡下：HP = 基础 × 倍率 × BluntFraction；两者都扣耐久并 clamp ≥ 0；`IsBroken` 的甲按 Unarmored 处理
  - `static int ShotsToKill(float hp, DamagePacket p, bool assumePenetrated)`（向上取整，至少 1）、`static float SecondsToKill(int shots, float rpm)`（(shots − 1) × 60 / rpm）——M2 调手感时直接用
- 测试必须包含：`Unarmored_AlwaysPenetrates`、`Head_SkipsArmorAndUsesMultiplier`、`Blocked_HitDealsBluntDamageAndWearsArmor`、`BrokenArmor_TreatedAsUnarmored`、`ShotsToKill_ThirtyDamageNeedsFourShots`、`SecondsToKill_FourShotsAt600RpmIsPointThree`、`Resolve_IsDeterministicForSameSeed`

#### R1.2 Ballistics（M2「弹道下坠」的纯函数）
- `static float TimeOfFlight(float distance, float muzzleVelocity)` = d / v（v1 不算空气阻力）
- `static float Drop(float distance, float muzzleVelocity, float gravity = 9.81f)` = ½·g·t²
- `static bool TryGetAimAngle(float distance, float muzzleVelocity, out float angleRad, float gravity = 9.81f)`：低角解 θ = ½·asin(g·d / v²)；g·d / v² > 1 时返回 false
- 测试：`TimeOfFlight_IsDistanceOverVelocity`、`Drop_At400MsAnd100mIsAboutZero31m`（0.3066 ± 0.001）、`TryGetAimAngle_OutOfRangeReturnsFalse`、`TryGetAimAngle_ZeroDistanceIsZero`

#### R1.3 VitalsModel（06 §8.4 #14）
```
enum VitalState { Alive, Downed, Dead }
sealed class VitalsModel
{
  float Health; ArmorState Armor; VitalState State; float BleedRemaining; int SelfRescueCharges;
  bool CanShoot => State == Alive;
  float MoveSpeedMultiplier   // Alive 1 / Downed 0.35（占位爬行）/ Dead 0
  bool IsBleedingOut => State == Downed;
  void Reset();                                   // 满血、State=Alive、Bleed=0
  void ApplyDamage(DamageResult r);               // Alive: 扣血，≤0 → Downed(Bleed=60)；Downed 再受伤 → 直接 Dead；Dead 忽略
  void Tick(float dt);                            // Downed: Bleed -= dt，≤0 → Dead
  bool Revive();                                  // 仅 Downed → Alive，Health = 40% Max（占位），Bleed=0
  bool TrySelfRescue();                           // 仅 Downed 且 SelfRescueCharges > 0 → 同 Revive，charges--
}
```
- `VitalsTuning`：`DownedBleedSeconds = 60`、`ReviveHealthFraction = 0.4`、`DownedMoveSpeed = 0.35`、`SoloSelfRescueCharges = 1`（队伍 > 1 人时 0）。
- 测试：`Damage_BelowZeroGoesDownedWith60sBleed`、`Downed_BleedsOutToDeadIn60s`、`Downed_TakingDamageDiesImmediately`、`Revive_RestoresFortyPercent`、`SelfRescue_SoloOnceOnly`、`Dead_IgnoresDamage`、`CanShoot_FalseWhileDowned`

#### R1.4 ItemDb + GridInventory（M3「10×6 网格背包与负重」）
```
enum LootTier { T0, T1, T2, T3, T4 }
sealed class ItemDef { string Id; string DisplayName; int Width; int Height; float WeightKg; int MaxStack; int Value; LootTier Tier; bool Stackable => MaxStack > 1; }
struct ItemStack { ItemDef Def; int Count; }
static class ItemDb { IReadOnlyList<ItemDef> All; ItemDef Get(string id); IReadOnlyList<ItemDef> ByTier(LootTier t); }
sealed class GridInventory
{
  GridInventory(int width = 10, int height = 6, float maxWeightKg = 25f);
  bool CanPlace(ItemDef def, int count, int x, int y, bool rotated);
  bool TryPlace(ItemDef def, int count, int x, int y, bool rotated);   // 可放进同 id 未满的堆叠
  bool TryAdd(ItemDef def, int count);                                  // 先找可堆叠的，再扫描所有位置 × 两种朝向
  int  Remove(string itemId, int count);                                // 返回实际移除数（从多个堆叠凑）
  ItemStack? TakeAt(int x, int y);
  bool Move(int x, int y, int toX, int toY, bool rotated);
  int  CountOf(string itemId);
  float TotalWeight; long TotalValue; int OccupiedCells; float WeightRatio;   // 总价 = Σ Value × Count
  ItemStack? At(int x, int y);
}
```
- 规则：矩形必须完全在网格内；目标格必须为空或同 id 且未满的堆叠；放入后 `TotalWeight ≤ MaxWeightKg`，否则拒绝（负重 v1 = 装不下，不做减速；`WeightRatio` 留给 Gameplay 做减速）。旋转 = 宽高互换。
- `ItemDb` 占位物品 ≥ 16 件、五档都有、每档 ≥ 3 件（中文名；尺寸 1×1 到 2×3；可堆叠的如子弹 / 绷带 `MaxStack` 10–30；价值以 C = 10,000 为单位换算：T0 100–300 / T1 500–1,200 / T2 2,000–5,000 / T3 8,000–20,000 / T4 30,000–80,000，占位）。
- 测试：`Grid_IsTenBySix`、`Place_RejectsOutOfRange`、`Place_AcceptsRotation`、`TryAdd_FillsStacksFirst`、`TryAdd_ReturnsFalseWhenNoRoom`、`Weight_RefusesOverload`、`Remove_SpansMultipleStacks`、`Move_ToOccupiedFails`、`TotalValue_SumsValueTimesCount`、`Determinism_AutoPlaceIsOrderStable`

#### R1.5 LootRoller（03-balance §2.1，全部占位）
- `LootTuning`：
  - `GlobalTierWeights = { 60, 25, 10, 4, 1 }`（T0–T4）
  - `enum ContainerKind { DeskDrawer, Pantry, TrashBin, FileCabinet, Locker, Toolbox, ServerRack, MedCabinet, Safe, LockedOffice, DataCore, OperatingRoom, BossChest, Vault, PenthouseSafe }`
  - 每种容器的 `LootProfile { int[] TierWeights(5); int MinItems; int MaxItems; }`，主档位按 03 §2.1 表：抽屉/茶水间/垃圾桶 T0 为主（85/14/1/0/0，1–2 件）；文件柜/储物柜/工具箱 T1 为主（35/50/12/3/0，1–3 件）；机柜/医疗柜/保险箱 T2 为主（10/30/45/14/1，1–3 件）；上锁办公室/数据核心/手术室 T3 为主（0/15/35/42/8，2–3 件）；Boss 箱/金库/观景层保险柜 T4 为主（0/0/20/50/30，1–2 件）
  - 可堆叠物品每堆数量 `rng.Next(1, min(MaxStack, 30) + 1)`
- `LootRoller`：`LootRoller(System.Random rng)`；`LootTier RollTierGlobal()`；`LootTier RollTier(LootProfile p)`；`ItemDef PickItem(LootTier t)`（档内等权）；`List<ItemStack> Roll(ContainerKind k)`（件数在 Min–Max 内，每件独立 roll 档位 → 档内挑物品 → 堆叠数）。
- 测试：`Determinism_SameSeedSameSequence`（两个 roller 同 seed 连续 100 次 `Roll(ServerRack)` 逐项相等）、`GlobalTierShare_MatchesSixtyTwentyFiveTenFourOne`（20,000 次，各档 ±2 个百分点绝对误差）、`Roll_RespectsItemCountRange`、`Profile_EachKindHasWeightsSummingPositive`、`PickItem_ReturnsItemOfRequestedTier`

#### R1.6 RunState（对局规则总装）
```
enum SpawnSide { Bottom, Top }                 // 对应 LevelGen.SpawnEnd，但 Rules 不引用 LevelGen
enum RaidPhase { Infiltration, Sweep, Decision, Extraction, Closing }
enum RaidOutcome { None, Extracted, Dead, Timeout }
enum ExtractionAvailability { Usable, NotYourEnd, GateNotPulled, ClosedFinal, RaidOver }
enum ExtractionVisibility { Hidden, VisibleUsable, VisibleUnusable }
enum RaidEventKind { RaidStarted, PhaseChanged, GatePulled, FinalClosure, LastWarning, ChannelStarted, ChannelCancelled,
                     ChannelCompleted, MemberDowned, ReviveStarted, ReviveInterrupted, MemberRevived, MemberDied,
                     TeamWiped, ElevatorSummoned, RaidEnded }

sealed class ExtractionDescriptor { string Id; int FloorIndex; SpawnSide Owner; bool Gated; int GateId; bool ClosesInFinalThreeMinutes; float ChannelSeconds; string Label; }
sealed class GateDescriptor { int Id; int FloorIndex; SpawnSide Controls; }
sealed class RunConfig
{
  float DurationMinutes = 30; float FinalClosureMinutes = 3; float LastWarningMinutes = 2; float ClosingPhaseMinutes = 2;
  int ElevatorCards = 2; float ElevatorSummonMin = 5, ElevatorSummonMax = 10;
  SpawnSide LocalSide = SpawnSide.Bottom; System.Random Rng;   // 必填
  float DownedBleedSeconds = 60; float ReviveSeconds = 5; float ReviveHealthFraction = 0.4;
}
sealed class RaidEvent { float Elapsed; RaidEventKind Kind; string Message; string SubjectId; }
sealed class TeamMember { string Id; int TeamId; VitalsModel Vitals; string ChannelId; float ChannelProgress; bool Extracted; }

sealed class RunState
{
  RunState(RunConfig cfg, IReadOnlyList<ExtractionDescriptor> extractions, IReadOnlyList<GateDescriptor> gates);
  void Start();  void Tick(float dt);
  float Elapsed;  float TimeRemaining;  RaidPhase Phase;  RaidOutcome Outcome;  bool IsOver;
  int LocalFloor;  void VisitFloor(int floorIndex);
  // 队伍
  TeamMember AddMember(string id, int teamId);  TeamMember Local;  int MemberCount;  TeamMember MemberAt(int i);
  DamageResult DamageTo(string memberId, DamagePacket p);     // 走 DamageResolver → Vitals；触发灭队检查；对正在读条的成员 CancelChannel
  // 倒地 / 救援
  bool BeginRevive(string reviverId, string targetId);  void InterruptRevive(string reason);  float ReviveProgress; bool ReviveInProgress;
  bool TrySelfRescue(string memberId);
  // 撤离
  bool IsUsable(string id);  ExtractionAvailability Availability(string id);  ExtractionVisibility Visibility(string id);
  bool BeginChannel(string memberId, string id);  void CancelChannel(string memberId);
  float ChannelProgress(string memberId);  float ChannelDuration(string id);
  // 拉闸 / 电梯卡
  bool PullGate(int gateId);  bool IsGatePulled(int gateId);
  int ElevatorCardsRemaining;  bool TryUseElevatorCard(out float summonSeconds);
  // 事件
  event System.Action<RaidEvent> Raised;  List<RaidEvent> Events;
}
```
**时钟与阶段**
- `Tick` 累加 `Elapsed`；`Phase` 由已过分钟决定：`<5 Infiltration / <15 Sweep / <22 Decision / <28 Extraction / ≥28 Closing`；变化时 raise `PhaseChanged`。
- 一次性事件（各只触发一次，都 raise + 广播文案）：
  - `Elapsed ≥ (30 − 3) min` → `FinalClosure`：每个出生端关闭 1 个免费点——取 `ClosesInFinalThreeMinutes == true` 的那个（`ExtractionPlan.FinalClosureIds` 已决定是哪个；适配器负责把该标记翻译进来）；文案含两端各关了哪个 Id
  - `Elapsed ≥ (30 − 2) min` → `LastWarning`（Closing 阶段开始）
  - `Elapsed ≥ 30 min` → `Outcome = Timeout`，`IsOver = true`，raise `RaidEnded`；此后一切读条 / 拉闸 / 救援返回 false
- `Tick` 先推进时钟事件，再推进流血（`VitalsModel.Tick`）、救援进度、读条进度。

**撤离规则**（`Availability`，对 **本地出生端** 而言；对端点永远 `NotYourEnd`）
- `Gated` 点：其 `GateId` 的闸未拉 → `GateNotPulled`；拉后 → `Usable`
- 免费点：`ClosesInFinalThreeMinutes && FinalClosure 已触发` → `ClosedFinal`；否则 `Usable`
- `IsOver` → `RaidOver`
- `Visibility`：本端免费点 → 未到过该层 `Hidden`，到过 → `VisibleUsable`（已关则 `VisibleUnusable`）；本端拉闸点 → 闸未拉 `Hidden`，拉后 `VisibleUsable`；**对端免费点 → 永远 `Hidden`；对端拉闸点 → 永远 `VisibleUnusable`**（06 §8.2 #14）
- 读条：`BeginChannel` 要求成员 `Alive`、点 `Usable`、`!IsOver`；成功后 `ChannelProgress` 在 `Tick` 里按 dt 累加，≥ `ChannelDuration`（取描述结构的 `ChannelSeconds`）→ `Member.Extracted = true`，raise `ChannelCompleted`；若是本地成员 → `Outcome = Extracted`，`IsOver = true`。`CancelChannel` 把进度清零（"取消重来"）。对任一成员 `DamageTo` 时若 HpDamage > 0 → 取消其读条并 raise `ChannelCancelled`。

**拉闸**：`PullGate` 要求闸存在且未拉、`!IsOver`；成功后该端所有 `GateId == gateId` 的点变 `Usable`，raise `GatePulled`（文案含端 / 层 / 激活了哪两个点 Id）。重复拉返回 false。

**电梯卡**：`TryUseElevatorCard` 有卡则卡数 −1，`summonSeconds = rng.Next(5, 11)`（浮点），raise `ElevatorSummoned`；无卡 false。（等待本身留 backlog，TowerRuntime 不改。）

**队伍与灭队**
- `AddMember` 建 `VitalsModel`（`SelfRescueCharges` = 该队 1 人时 1，否则 0；以**首次 Tick 时**的队伍人数为准，允许先 Add 后 Start）。本地成员 = **第一个 Add 的成员**，适配器必须先 Add 本地。
- 灭队：每次 `DamageTo` / `Tick` 后，若某队**所有**成员都 `Downed` → 该队全部成员置 `Dead`，raise `TeamWiped`；本地成员所在队灭队 → `Outcome = Dead`，`IsOver = true`。**单人不成队**（`count < 2`）不触发灭队，独狼倒地走 60s 流血与 1 支自救针；流血倒满才 `Dead`。
- 本地成员 `Dead`（任何原因）→ `Outcome = Dead`，`IsOver = true`，raise `MemberDied` + `RaidEnded`。
- 救援：`BeginRevive` 要求 reviver `Alive`、target `Downed`、同队、`!IsOver`；成功 raise `ReviveStarted`，`Tick` 累计到 `ReviveSeconds` → `target.Vitals.Revive()`，raise `MemberRevived`；`InterruptRevive(reason)` 把进度清零并 raise `ReviveInterrupted`（reason 进 Message）。**reviver 受到 HpDamage > 0 的 `DamageTo` 时立即中断**（"可打断"）；reviver 变为非 `Alive`、或 target 已非 `Downed` 时在 `Tick` 里自动中断。一次只能有一个进行中的救援（单机 v1）。
- `TrySelfRescue(memberId)` → `VitalsModel.TrySelfRescue()`，成功 raise `MemberRevived`。

**事件文案**（中文、给 HUD 直接显示，含关键数字）：例：`拉闸：F1端 · F3 · 已激活 F3-FireStair、F3-Freight`、`最后 3 分钟：每端关闭 1 个免费撤离点`、`最后警告：2 分钟`、`撤离成功：F4-WindowBasket`。

**测试必须包含**（`RunStateTests.cs`，用 `SlicePlanner` 无关的手写描述结构，固定 seed）：`Clock_EntersClosingPhaseAt28Min`、`FinalClosure_ClosesOneFreePointPerEndAt27Min`、`LastWarning_RaisesOnce`、`Gate_PullActivatesGatedPointsAndRaises`、`GatedPoint_NotUsableBeforeGate`、`OpponentEndPoints_NeverUsable`、`OpponentFreePoints_AlwaysHidden`、`OpponentGatedPoints_VisibleButUnusable`、`OwnFreePoint_HiddenUntilFloorVisited`、`Channel_CompletesAndSetsExtracted`、`Channel_CancelResetsProgress`、`Channel_InterruptedByDamage`、`Channel_RefusedWhileDowned`、`Channel_RefusedAfterRaidOver`、`Timeout_WhenClockEnds`、`SoloDowned_BleedsOutToDead`、`TeamWipe_AllDownedKillsTeam`、`TeamWipe_DoesNotTriggerWhileOneAlive`、`Revive_TakesFiveSeconds`、`Revive_InterruptedByDamage`、`SelfRescue_SoloOnce`、`ElevatorCards_TwoUsesThenFalse`、`Tick_DoesNotAllocate`（用 `GC.GetAllocatedBytesForCurrentThread()` 前后差 = 0，Tick 1000 次，含事件触发）、`Determinism_SameSeedSameEvents`

### WP-R2 对局接入（R1 全绿门之后）

#### R2.1 `Gameplay/Raid/RaidSession.cs`
- `[DisallowMultipleComponent] sealed class RaidSession : MonoBehaviour`，挂在 `TowerRuntime` 同一物体上。
- 字段：`public bool DebugKeys = true;`、`public Key DamageKey = Key.K;`、`public Key SelfRescueKey = Key.H;`、`public Key GateKey = Key.G;`、`public Key RestartKey = Key.R;`、`public float DebugDamage = 35f;`、`public SpawnSide LocalSide = SpawnSide.Bottom;`、`public string Hint`（给 HUD）。
- `RunState Run { get; private set; }`、`TowerRuntime Tower`。
- `void InitializeFrom(RaidPlan raid, SpawnSide side)`（**public，PlayMode 测试用它，不依赖几何**）：翻译 `raid.Extraction`：
  - `PlannedExtraction` → `ExtractionDescriptor { Id, FloorIndex, Owner = OwnerEnd==Bottom ? Bottom : Top, Gated = GateId >= 0, GateId, ClosesInFinalThreeMinutes = p.ClosesInFinalThreeMinutes || plan.FinalClosureIds.Contains(p.Id), ChannelSeconds = p.Point.ChannelSeconds (若 ≤0 则按 Kind：FireStair 20 / Freight 25 / WindowBasket 25 / RoofRappel 30), Label = p.Point.Label }`
  - `ExtractionGate` → `GateDescriptor { Id, FloorIndex, Controls }`
  - `RunConfig { LocalSide = side, Rng = new System.Random(raid.Seed * 31 + 7) }`；`AddMember("local", 1)` 作为本地成员；`Start()`
- `Start()`：找 `TowerRuntime`（同物体或 `FindObjectOfType`），若 `Tower.Raid == null` 则 `Tower.Initialize(Tower.Seed)`，然后 `InitializeFrom(Tower.Raid, LocalSide)`，再为本地端的 4 个撤离点各生成 `ExtractionChannel`、为两个闸点各生成 `GateSwitch`（位置：`Point.Center` / `Gate.Center`，世界 y = `Tower.LevelY(floorIndex)`；父节点 = 本物体，**不挂到流式楼层下**，楼层卸载不影响触发器）。
- `Update()`：`Run.LocalFloor = Tower.ActiveFloor; Run.VisitFloor(ActiveFloor); Run.Tick(Time.deltaTime);`；调试键（`DebugKeys && !isCapture && Cursor.lockState == Locked`）：K → `Run.DamageTo(local, new DamagePacket { BaseDamage = DebugDamage, Ammo = T2, Zone = Thorax })`；H → `Run.TrySelfRescue(local)`；G → 拉本端闸；R → `Tower.Initialize(Tower.Seed)` 重开一局。`isCapture` = 命令行含 `-towerCapture`，batchmode 下 `DebugKeys` 也强制 false。
- 公开 `IReadOnlyList<RaidEvent>` 转发 + `event Action<RaidEvent> RaidEventRaised`，供 HUD 订阅。
- 零改动点：**不改** `TowerRuntime` 的电梯逻辑、不改 `MapHud`。

#### R2.2 `ExtractionChannel` / `GateSwitch`
- `ExtractionChannel : MonoBehaviour`：`Init(RunState run, string id, Vector3 center)` → 加 `BoxCollider`（3.5 × 3 × 3.5，`isTrigger`）；每帧（用 `Update` + `Physics.ComputePenetration` 或 `OnTriggerStay` 均可，但 Physics 触发要求玩家有 `Rigidbody`——**CharacterController 没有 Rigidbody 时 OnTriggerStay 不会对 Kinematic 触发器触发**，所以用**距离判定**：`Vector3.Distance(player.position, center) ≤ 1.75 && |dy| ≤ 2` 更稳）判断本地玩家是否在区内：在区内且 `run.IsUsable(id)` 且本地 `Alive` → `run.BeginChannel(local, id)`（幂等）；离开 / 不可用 / 非 Alive → `run.CancelChannel(local)`。把"可用 / 不可用原因"写进 `Hint`（`撤离中 12.3 / 20 s` / `需要拉闸` / `已关闭` / `不是你的撤离点`）。
- `GateSwitch : MonoBehaviour`：`Init(RunState run, int gateId, Vector3 center)`，同样 1.75 m 距离判定；在区内显示 `Hint = "E 拉闸"`，按 E → `run.PullGate(gateId)`。

#### R2.3 `PlayerVitals` + 既有文件小改
- `PlayerVitals : MonoBehaviour`（挂在玩家上，`RequireComponent(typeof(FirstPersonController))`）：`VitalsModel Model { get; }`、`void Bind(RunState run, TeamMember member)`（RaidSession 初始化后调用，`Model = member.Vitals`）；`public ArmorTier StartingArmor = ArmorTier.Class2;`（占位，便于演示穿透矩阵；Bind 时若 Model 的甲为 Unarmored 则按此赋满耐久）；Awake 缓存控制器原始 `walkSpeed / sprintSpeed / crouchSpeed`；`LateUpdate` 把三者设为 原值 × `Model.MoveSpeedMultiplier`，并设 `controller.AllowJump = Model.CanShoot`；`public bool CanShoot => Model != null && Model.CanShoot`。
- `HitscanWeapon.Update` 开头：`if (_controller != null && _controller.TryGetComponent(out PlayerVitals pv) && !pv.CanShoot) return;`
- `FirstPersonController`：`public bool AllowJump = true;`，`UpdateMove` 里 `if (input.Jump.WasPressedThisFrame() && AllowJump) lastJumpPressedAt = Time.time;`
- `TowerRuntime`：`[Header("Raid rules")] public bool StartRaidSession = true;`；`Initialize` 末尾：`if (StartRaidSession && !captureMode && GetComponent<RaidSession>() == null) gameObject.AddComponent<RaidSession>();`（`captureMode` 用 `Start` 里已有的 `-towerCapture` 判断，提成字段）。

#### R2.4 `UI/RaidHud.cs`（OnGUI，风格参考 `PerfHud` / `MapHud`）
- 命令行含 `-towerCapture` 或 `DebugKeys == false && Application.isBatchMode` 时不画。
- 右上：`mm:ss` + 阶段名（进楼 / 搜刮 / 选择 / 撤离窗口 / 关闭）；最后 3 分钟数字变红。
- 左下：HP 条 + 数字、护甲等级与耐久条；状态文字：`倒地 · 流血 43s · 队友救援 / H 自救`、`救援中 3.2 / 5 s`。
- 屏幕中央下方：读条时 `撤离中 12.3 / 20 s` + 进度条。
- 右下：最近 4 条事件文案（`RaidEvent.Message`），每条 8 秒淡出。
- 顶部中间：`Hint`。
- 结局覆盖：`撤离成功` / `阵亡` / `未撤离（超时）` + `R 重开`。
- 不做任何场景 / prefab 改动；不引用 `MapHud`。

#### R2.5 PlayMode 冒烟（`tests/PlayMode/RaidSessionSmokeTests.cs`，`[UnityTest]`）
- `RaidSession_InitializesFromPlanAndTicks`：新建 GO 加 `RaidSession`，`InitializeFrom(SlicePlanner.Generate(1), SpawnSide.Bottom)` → `Run != null`、`TimeRemaining ≈ 1800`、`Phase == Infiltration`、成员 1 个；`Run.Tick(6 * 60)` → `Phase == Sweep`；三次 `DamageTo(local, 35 T2 Thorax)`（先 `StartingArmor` 无关：直接用 Run）→ `Local.Vitals.State == Downed`；`DestroyImmediate`。
- `RaidSession_SpawnsFourChannelsAndTwoGates`：同上初始化后，`GetComponentsInChildren<ExtractionChannel>().Length == 4`、`GateSwitch == 2`，且 4 个 channel 的 Id 都属于 Bottom 端。
- 这两条**不加载场景、不建几何**，几秒内跑完；用 `-testFilter "EscapeFromWork.Tests.RaidSessionSmokeTests"` 单跑。

---

## 6. 工作流程（DeepSeek 按序执行）

0. **编译门（先于一切）**：每次跑测试前，测试日志里 `error CS` 必须为 0；XML 的 `total` 必须等于"基线 + 本包新增测试数"——Unity 在编译失败时会继续用缓存 DLL，测试照样全绿，所以**只看 total 不看日志会被骗**。
1. 开工快照：§3.3 的 `git status --porcelain` + `git diff --stat` 存档；记录 HEAD `9163bbf`。
2. **基线**：全量 EditMode 一次（命令见下），记录 XML `testcasecount` / `result`（生成器会话加了测试，**不要用文档里的旧数字 226 / 327**，以这次实跑为准）。
3. R1.0 地基 → 编译门（空 Rules 程序集被识别）。
4. R1.1–R1.6 逐模块：写代码 + 写测试 → 单类跑（`-testFilter "EscapeFromWork.Tests.DamageModelTests"` 等）→ 过了再下一个。每个模块完成就在 §8 填一行。
5. **R1 全绿门**：全量 EditMode，`result="Passed"`、`total == 基线 + 新增`、日志无 `error CS`。不过门不许开 R2。
6. R2.1 → R2.2 → R2.3 → R2.4；每步编译门；R2.5 两条 PlayMode 单跑。
7. 收工：全量 EditMode 再跑一次；`git status --porcelain` 与 §4 清单逐行比对；禁区文件 `git diff --stat` 与快照比对；填 §8「实现现状」；向用户汇报（基线 / R1 后 / R2 后的 total、改了哪些既有文件各多少行、未做事项）。

命令模板（`Tuanjie.exe` 起的是分离进程，**不带 `-quit`**，等 `Get-Process Tuanjie` 为空再读 XML）：
```
# 全量 EditMode（约 10 分钟）
F:\Workspace\UNITY\2022.3.62t18\Editor\Tuanjie.exe -batchmode -projectPath "F:\Workspace\ESCAPE FROM WORK\game" -runTests -testPlatform EditMode -testResults "F:\Workspace\ESCAPE FROM WORK\build\rules-editmode.xml" -logFile "F:\Workspace\ESCAPE FROM WORK\build\rules-editmode.log"
# 单类
... -testPlatform EditMode -testFilter "EscapeFromWork.Tests.RunStateTests" -testResults ... -logFile ...
# PlayMode 冒烟
... -runTests -testPlatform PlayMode -testFilter "EscapeFromWork.Tests.RaidSessionSmokeTests" -testResults "...\build\rules-playmode.xml" -logFile "...\build\rules-playmode.log"
# 读结果
Select-String -Path build\rules-editmode.xml -Pattern '<test-run' | Select-Object -First 1
Select-String -Path build\rules-editmode.log -Pattern 'error CS'
```
（`build/` 不在仓库里就用 `%TEMP%`；结果路径必须是绝对路径。）

---

## 7. 验收手册（Kimi K3.1 Pro）

> 你只做验收，不改代码；发现问题写进 §7.4 记录表并给出 file:line 证据，由 GLM 返工。先读 §1–§4 建立边界感，再按 7.2 逐项打勾。

### 7.1 DeepSeek 收工时应交付（缺一项直接打回）
- §8「实现现状」已填：文件清单、三次 `testcasecount`（基线 / R1 后 / R2 后）、既有文件改动行数、未做事项、编辑器行尾改写清单
- §4 之外没有任何文件被动；禁区文件 diff 与开工快照一致（DeepSeek 应能出示快照文件）
- 没有 commit（HEAD 仍是 `9163bbf` 或其后由用户 / GLM 提交的生成器提交，**没有本包的提交**）

### 7.2 验收步骤
1. **边界**：`git status --porcelain`，逐行对照 §4；`git diff --stat` 看 `TowerRuntime.cs / HitscanWeapon.cs / FirstPersonController.cs / 三个 asmdef` 的行数是否在上限内；禁区路径的 `git diff --stat` 与开工前一致。
2. **Rules 纯度**：
   - `Select-String -Path game\Assets\_Project\Scripts\Rules\*.cs -Pattern 'using UnityEngine|Mathf|Vector2|Debug\.|ScriptableObject|UnityEngine\.Random|new System\.Random|DateTime\.Now|Stopwatch'` → 期望**零命中**（`System.Random` 实例一律在 Rules/ 之外创建，经 `RunConfig.Rng` / 构造函数注入）
   - `EscapeFromWork.Rules.asmdef` 含 `"noEngineReferences": true`、`references` 为空
   - `Select-String -Path game\Assets\_Project\Scripts\Rules\*.cs -Pattern ' 占位'` → 每个 Tuning 文件都有；`DamageModel.cs / RunState.cs / GridInventory.cs / LootRoller.cs` 里除 Tuning 外无裸数字（允许 0、1、−1、数组长度、索引）
3. **编译门 + 全量**：确认没有 `Tuanjie` 进程后跑 §6 的全量 EditMode；日志 `error CS` = 0；`result="Passed"`；`total == §8 基线 + (Rules 子目录 [Test] 数)`（用 `(Select-String -Path game\Assets\tests\EditMode\Rules\*.cs -Pattern '\[Test\]').Count` 核对）。
4. **测试名齐全**：§5 每个模块列出的"测试必须包含"名字全部存在（`Select-String -Pattern 'void <Name>\('`）；缺一个 = 打回。
5. **PlayMode 冒烟**：§6 的 PlayMode 单跑命令；2 条 Passed。
6. **代码审读**（每条给出 file:line 证据，填进 7.4）：
   - `RunState.Tick` 及其调用链：无 `new` / LINQ / lambda / 接口 foreach；`Tick_DoesNotAllocate` 测试确实用 `GC.GetAllocatedBytesForCurrentThread()` 且跨过了 27 分钟与 28 分钟的事件点（否则事件路径没被测到）
   - 撤离：对端免费点永远 Hidden、对端拉闸点 VisibleUnusable、本端免费点到层才可见、本端拉闸点拉闸后可见；27:00 关 `ClosesInFinalThreeMinutes` 的免费点（每端恰 1 个）；28:00 LastWarning；30:00 Timeout；结束后 `BeginChannel / PullGate / BeginRevive` 全 false
   - 读条：`BeginChannel` 幂等；`CancelChannel` 清零；`DamageTo` 且 HpDamage > 0 取消；`ChannelSeconds` 来自描述结构
   - 倒地链：Alive → Downed(60s) → Dead；Downed 再受伤 → Dead；Revive 5s → 40%；InterruptRevive 清零；单排自救 1 次；全队 Downed → 全 Dead 且本地队灭队 → Outcome Dead
   - 伤害：护甲只覆盖 Thorax/Stomach；穿透走矩阵 × 耐久修正；挡下 = 钝伤 + 扣耐久；`IsBroken` 按 Unarmored；`Resolve` 的随机只来自传入 rng
   - 背包 / 掉落：10×6、旋转、堆叠优先、负重拒绝、`TotalValue` 正确；Loot 同 seed 同序列；档位分布 60/25/10/4/1
   - R2：`RaidSession.InitializeFrom` 的描述翻译与 §5 R2.1 一致（尤其 `ClosesInFinalThreeMinutes` 取并集、`ChannelSeconds` 回退表）；触发器父节点不在流式楼层下；`-towerCapture` 下 HUD 不画、调试键关闭、`AddComponent<RaidSession>` 不执行；`PlayerVitals` 每帧恢复原始速度 × 倍率（而不是累乘）
7. **手玩（可选，有 GUI 时）**：打开 `TowerTest`，Play；右上倒计时在走；按 K 三次 → 倒地、速度变慢、左键不开枪、按 H 自救回到 40 血；按 G 拉闸 → 广播；走到本端任一可用撤离点（或临时把 `RaidSession.DebugKeys` 下的跳层用 E/Q）→ 读条 → "撤离成功"；按 R 重开。

### 7.3 打回标准（任一命中即打回，写明 file:line）
- 编译错 / 任一既有测试挂 / `total` 与新增数不符 / 日志有 `error CS`
- §5 列出的必须测试缺任一；`Tick_DoesNotAllocate` 或 `Determinism_*` 缺失或被弱化
- 禁区被动；`git` 写操作痕迹（stash 列表非空、HEAD 变化、工作区出现本包提交）
- Rules 里出现 `UnityEngine` 引用、`UnityEngine.Random`、内部 `new System.Random`、Tick 分配
- 数值散落在逻辑代码里；或擅自"定稿"了 TTK / 物价（Tuning 里应标 占位）
- R2 既有文件改动超上限；`-towerCapture` 路径行为改变
- §8 未填或与实际不符

### 7.4 验收记录（Kimi 填）
| 项 | 结果 | 证据 / 备注 |
|---|---|---|
| 边界（§4 清单 / 禁区 diff） | ☐ | |
| Rules 纯度（grep / asmdef） | ☐ | |
| 编译门 / 全量 EditMode total = 基线 + 新增 | ☐ | 基线 ___ · 实跑 ___ · 新增 [Test] ___ |
| 必须测试名齐全 | ☐ | |
| PlayMode 冒烟 2/2 | ☐ | |
| Tick 零分配（含事件点） | ☐ | |
| 撤离 / 读条 / 拉闸 / 时钟事件 | ☐ | |
| 倒地 / 救援 / 灭队 | ☐ | |
| 伤害矩阵 / 护甲 | ☐ | |
| 背包 / 掉落 / 确定性 | ☐ | |
| R2 翻译与 capture 不变 | ☐ | |
| 结论 | 通过 / 打回 | 打回项： |

---

## 8. 实现现状（收工记录）

- 开工快照：HEAD `f161b8c`（比本文写作时的 `9163bbf` 又推进了一次，另一会话已提交过）；快照文件 `%TEMP%\efw-rules\baseline-head.txt`、`baseline-status.txt`、`baseline-diffstat.txt`
- 提交：`c948128`（规则层 10 文件 + 57 条 EditMode + 本文）、`0098f92`（R2 接入 6 文件 + 既有文件小改）；已推送 `origin/main`（`d33b709`，`git ls-remote` 核对一致）
- 基线 EditMode：`testcasecount = 418`，`result = Passed`（417 通过 / 0 失败 / 1 跳过），时间 `2026-11-28 23:49:56`，来源 `game/TestResults/wp4a-cal3.xml`（另一会话的实跑，本包未自起一次干净基线）
- R1 全绿门：`testcasecount = 475`（= 418 + 57 条新增），`result = Passed`（474 通过 / 1 跳过 / 0 失败），`%TEMP%\efw-rules\efw-r1-full.xml`，`00:03:39 → 00:13:55`
- R2 后（第一次复核）：EditMode `testcasecount = 502` / `passed = 484` / `failed = 17` / `skipped = 1`，`%TEMP%\efw-rules\efw-final-editmode.xml`，`00:23:33 → 00:33:49`；17 条红的全部属于另一会话当时未完成的生成器测试（`EveryZoneHasExactlyOneMainCorridor` / `NormalRooms_*` / `ZoneCorridorShareStaysInBudget` / `AreaHistogram_*` / `Fill_*`），本包 475 条 0 失败
- R2 后（最终复核，收口数字）：EditMode `testcasecount = 550` / `passed = 546` / `failed = 2` / `skipped = 2`，`error CS = 0`，`%TEMP%\efw-rules\efw-final2-editmode.xml`，`03:20:26 → 03:31:15`；两条红的都是另一会话的 `NoSingleRouteNormalRooms(1)` 与 `(7)`，本包 57 条 EditMode 全部 Passed（已按类名逐条核对）
- 合并后全量（生成器 WP4c/4e 也落地之后）：`game/TestResults/wp4c.xml`，`testcasecount = 553` / `passed = 552` / `failed = 0` / `skipped = 1` / `result = Passed`（2026-11-29 04:04，本包 57 条 + 另一会话新增 共 553；`error CS = 0`）
- PlayMode 冒烟 `4 / 4`（既有 2 条 + 新增 2 条），`%TEMP%\efw-rules\efw-playmode3.xml`，`03:19:36 → 03:19:40`；合并后再次全跑 `4 / 4`（`%TEMP%\efw-rules\efw-gate-playmode.xml`，2026-11-29 04:05:34）；另跑一次 `-testFilter EscapeFromWork.Tests.RunStateTests` 24/24 通过（`efw-editmode-check.xml`），确认改 asmdef 顺序后仍然编译正确
- 新建文件（行数）：
  - Rules：`DamageTuning.cs` 42、`DamageModel.cs` 218、`Ballistics.cs` 58、`VitalsModel.cs` 171、`ItemDb.cs` 180、`GridInventory.cs` 457、`LootTuning.cs` 113、`LootRoller.cs` 111、`RunState.cs` 1083、`EscapeFromWork.Rules.asmdef`（`noEngineReferences: true`、`references: []`）
  - R2：`Gameplay/Raid/RaidSession.cs` 260、`Gameplay/Raid/ExtractionChannel.cs` 89、`Gameplay/Raid/GateSwitch.cs` 60、`Gameplay/Player/PlayerVitals.cs` 61、`UI/RaidHud.cs` 210
  - 测试：`DamageModelTests.cs` 123、`BallisticsTests.cs` 39、`VitalsModelTests.cs` 103、`GridInventoryTests.cs` 134、`LootRollerTests.cs` 91、`RunStateTests.cs` 393、`RaidSessionSmokeTests.cs` 88
- 既有文件改动（`git diff --numstat`）：`TowerRuntime.cs` +9/−6、`HitscanWeapon.cs` +3/−0、`FirstPersonController.cs` +3/−1、`Tests.EditMode.asmdef` +1/−0、`Tests.PlayMode.asmdef` +2/−0、`Gameplay.asmdef` +1/−0、`UI.asmdef` +1/−0
- 编辑器行尾改写：无——几次编辑器会话都没有改写 `URP-HighFidelity-Renderer.asset` / `ShaderGraphSettings.asset` / `.mat`，`git status` 里始终没有这些文件
- 未做 / 已知缺陷 / 对 §5 的偏离（含理由）：
  1. `RaidEvent` 实现为 `struct`（§5 写作"事件"未定类型）：Tick 内零分配需要值类型，且文案必须提前生成。
  2. `RunState` 的所有事件文案在构造 / `AddMember` 时预生成，`Tick` 内不拼字符串；`Events` 容量 64，满了只回调不入列表（`Tick_DoesNotAllocate` 用 `GC.GetAllocatedBytesForCurrentThread` 验证）。
  3. **独狼不灭队**：`CheckTeamWipes()` 里 `count < 2` 直接跳过。原实现把"单人队倒地"当成全员倒地立刻 `Dead`，独狼没法用那 1 支自救针；离线自测与编辑器实跑都复现了同一处（`Channel_RefusedWhileDowned` / `SelfRescue_SoloOnce` / `SoloDowned_BleedsOutToDead` 三条）。§5 R1.6 的灭队条目已同步补上这条规则。
  4. 新增 `VitalsModel.SetBleedSeconds(float)`（仅 `Downed` 生效）：让 `RunConfig.DownedBleedSeconds` 真正传到模型，§5 原签名没列。
  5. `RaidSession` 对两个闸都建代理（不按本端过滤）：对端的闸被拉下只改变对端可用性，但它是世界里真实存在的房间。
  6. `TowerRuntime.Start()` 改为先扫命令行置 `captureMode`、再 `Initialize`、最后条件启动 `AutoCapture()`；`-towerCapture` 的行为等价（未做像素级对比，只在 batchmode 下确认没挂 `RaidSession`）。
  7. PlayMode 冒烟不加载场景：直接 `new GameObject` 建 `RaidSession`，`InitializeFrom(SlicePlanner.Generate(1), SpawnSide.Bottom)`。
  8. `GridInventory` 用 `ulong` 位掩码记录占位，**宽×高 ≤ 64 格**；换成更大背包要改成多字掩码（当前 10×6 = 60 格足够）。
  9. 未做手玩验证（无头环境）：R2.3 的移动减速、禁跳、禁射只由代码审读 + 冒烟测试覆盖，没有真人手感结论。
  10. 离线自测工具链（可复现）：`mono.exe` + `mcs.exe` `/langversion:7.2` 编译 Rules + 测试 + `%TEMP%\efw-rules\minirunner\MiniRunner.cs`（反射跑 `[Test]`），不占编辑器；R2 依赖 UnityEngine，只能靠编辑器短跑抓编译错。


---

## 9. 风险

| 风险 | 对策 |
|---|---|
| 两个会话同时起编辑器 → 第二个实例报 "already open" 或互相覆盖 Library | §3.3 的 `Get-Process Tuanjie` 等待流程；宁可停下来问用户 |
| Unity 编译失败仍跑旧 DLL，测试"假全绿" | §6 步骤 0 编译门 + total 核对 |
| 占位数值被当成定稿写进 06 / 07 | Tuning 全部标注"占位"；§1 非目标明确；Kimi 打回标准含"擅自定稿" |
| `IReadOnlyList` foreach 装箱导致 Tick 分配 | §3.1 明令 for 索引；`Tick_DoesNotAllocate` 跨事件点测试 |
| CharacterController 无 Rigidbody 导致触发器不触发 | R2.2 用距离判定，不用 OnTrigger |
| `-towerCapture` 截图被 HUD / 调试键污染，干扰生成器会话的截图对比 | `RaidSession` / `RaidHud` 检测 `-towerCapture` 与 batchmode 自关闭 |
| 楼层流式卸载把撤离触发器一起销毁 | 触发器父节点 = RaidSession 物体，y 按 `Tower.LevelY` 放置 |
| DeepSeek 在 R1 未过门时就开始 R2 | §6 步骤 5 硬门；Kimi 核对 §8 的 R1 门数字 |

---

## 10. 本包之后的 backlog（不在本包做）
- 仓库 / 存档 / 死亡结算（01 §11：`profile.json` 原子写 + 版本迁移；M3）与物价曲线（06 §8.3 待定）
- 输入命令化（MoveCommand / FireCommand / InteractCommand）与 Rules 层"服务器直跑"演练（01 §3 / §10）
- 电梯召唤等待 5–10s 接到 `TowerRuntime`；电梯卡消耗接到交互
- 伤害接到 `HitscanWeapon` 射线（命中区碰撞体）、3 把办公武器（清单待定）、TTK 实测定稿 → 回填 `DamageTuning`
- 安全区（保险）容器、保险 / 免费配装（03-balance §2.4，未拍板）
- MapHud 显示 `RunState.Visibility`（T4，等生成器会话结束、`FloorTypes.cs` 稳定后再做）
