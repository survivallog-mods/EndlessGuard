# 光棱塔（Prism Tower）设计方案

日期：2026-12-01 · 状态：**已定稿（作者 2026-12-01 批准：安装缩放 0.50，要求出实施计划）** · 目标 mod：SurvivalLog.EndlessGuard

> 标【作者决议】的是作者已拍板的内容；标【实现裁定】的是写方案的人替作者做的选择，可随时推翻。
> 配图在 `assets/2026-12-01-prism-tower/`，全部为**示意图**（非渲染）；真实出图由实现期的离线自测产出。

## 修订 2026-12-03：接力支援网（作者决议，取代下文冲突处）

现行定稿的单页汇总（与磁暴线圈对照）见 `2026-12-03-defense-towers-design.md`。

**开关**：不设。`Defense.PrismTowerEnabled`、`Defense.PrismForwardingEnabled` 已于 2026-12-03 移除（作者：「不要开关」），注入、模型、支援网一律常开，只受 mod 总开关约束；下文 §3.5、§9 的 cfg 条目、§10 验证第 7 条作废。

下文 §1 / 非目标 / §3.1 / §3.3 / §3.4 / §6.4 / §7.2 / §10 里与之冲突的内容（射程 9、射程内直连、支援锁定、不链式、扩散固定 40%、每发 30、待机 8）以本节为准；官方计时器的正确方向见 DESIGN §2.10（`AttackTimerSeconds` 是已过秒数、往上加、调用前不看目标）。

| 项 | 定稿 |
|---|---|
| 支援连线 | 相邻两座光棱塔水平距离 ≤ **5 格**且同层（\|Δy\| ≤ 1.5）即连上；从主塔逐层接力，先直连（离主塔近的优先），不满 8 座再往外接，整网最多 **8 座** |
| 一座塔一个计时器 | 支援也算攻击：没有独立的支援锁定；合束后主塔与支援塔都重新走一个攻击间隔 |
| 射程 | 6 + 0.75 × N 格（单塔 6，满配 12），每发临时写组件 `AttackRangeSqr`、开火后还原 |
| 合束伤害 | 40 × (1 + 1.5N)，不变 |
| 攻速 | 冷却 = 1.8 s × (1 − 5% × N)，满配 1.08 s |
| 扩散 | 支援 ≥2 座触发、半径 2 格不变；比例 30% + 5% × N（N=2 时 40%，满配 70% = 364） |
| 耗电 | 主塔每发 40；每座支援塔每次支援 20；待机 5 |
| 无目标 | 射程内没有丧尸的塔不当主塔（不拉支援、不动计时器） |

数值表（N = 支援塔数）：

| N | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 |
|---|---|---|---|---|---|---|---|---|---|
| 射程（格） | 6 | 6.75 | 7.5 | 8.25 | 9 | 9.75 | 10.5 | 11.25 | 12 |
| 合束伤害 | 40 | 100 | 160 | 220 | 280 | 340 | 400 | 460 | 520 |
| 扩散比例 | — | — | 40% | 45% | 50% | 55% | 60% | 65% | 70% |
| 扩散（每只） | — | — | 64 | 99 | 140 | 187 | 240 | 299 | 364 |
| 冷却（名义，s） | 1.80 | 1.71 | 1.62 | 1.53 | 1.44 | 1.35 | 1.26 | 1.17 | 1.08 |
| 单发耗电 | 40 | 60 | 80 | 100 | 120 | 140 | 160 | 180 | 200 |

已知取舍（已向作者说明）：整张网一轮只出一发合束，由哪座塔打是随机的；长链时单个位置被照顾得稀，实机若嫌照顾不过来再给接力加跳数上限。

## 0. 配图

| 图 | 内容 |
|---|---|
| ![模型参考](assets/2026-12-01-prism-tower/01_model_reference.png) | ① Ska-Ara 模型与锚点估值 ② RA2 原版待机帧 ③ RA2 原版开火与支援光束 |
| ![待机](assets/2026-12-01-prism-tower/02_fx_idle.png) | 待机：镜组旋转 + 能量柱 / 镜面呼吸 |
| ![单塔开火](assets/2026-12-01-prism-tower/03_fx_fire_single.png) | 单塔开火 N=0：三层直线光束、命中闪光、开火时序 |
| ![合束开火](assets/2026-12-01-prism-tower/04_fx_fire_forward.png) | 合束开火 N=3：支援光束、主光束增粗、冲击光波、散射光束 |
| ![扩散判定](assets/2026-12-01-prism-tower/05_fx_shockwave_topdown.png) | 扩散判定俯视：半径 2 格（2026-12-02 由 1.5 调大；示意图仍按 1.5 画）与设备位尺度对照 |
| ![光束分层](assets/2026-12-01-prism-tower/06_fx_beam_layers.png) | 主光束三层宽度与随 N 增粗表 |

## 1. 背景与目标

磁暴线圈（99006）走通了「外部模型 + AssetBundle + 设备根契约 + 共享特效源码 + 离线自测出图」的路。本方案按同一条路复刻红警 2 盟军光棱塔，但**攻击机制不照抄线圈**：线圈是「在场台数常驻增伤」，光棱塔是原版的「支援合束」——每发实时判定、只有主塔输出、支援塔被占用；另加作者要求的「扩散伤害」作为 mod 扩展。

1. 新防御设备光棱塔：可制作、可安装，点选 / 悬停耐久 / 修理 / 搬动拆除 / 藤蔓 / 被咬六件事齐全，专属图标。
2. 攻击：单体直线光束，全设备射程最远、间隔比线圈快、单发最高。
3. 支援合束：射程 9 格内其他光棱塔向主塔射支援光束，每座 +150% 基础伤害，最多 8 座；支援塔锁定至主塔下一发（≈1.8 s）不开火。
4. 扩散（mod 扩展）：支援 ≥2 座时，命中点 2 格内其他丧尸各受总伤害 40% 的固定伤害，带冲击光波 + 散射光束。
5. 特效：待机镜组旋转 + 呼吸；开火三层直线光束随支援数增粗；支援光束；冲击光波；散射光束。

### 非目标

- 不做链式支援（Ares 的 `MaxNetworkSize`），原版无。
- 不做常驻 buff、不写配置行档位、不做巡检；合束是每发瞬时状态。
- 不做悬停联动行；没有常驻状态可显示。
- 支援光束本身不造成伤害（原版 `DummyWarhead`）。
- 不把光棱塔纳入经验升级名单（同线圈）。
- 不拆分重建模型镜组；模型不可分时退化为只做亮度呼吸。
- 不改官方伤害公式、扣血入口、选目标逻辑。
- 扩散伤害不做距离衰减。

### 反目标（做成了也算失败）

- 改了组件 `Attack` 没还原：下一发或其他塔伤害残留。
- 支援塔锁定不释放：塔群永久哑火。
- 扩散打到主目标两次，或打到范围外 / 隔层。
- 特效与伤害不同帧（线圈踩过：自己按计时器空放）。
- 特效实机看不见或不像（线圈踩过：没标定相机、凭想象做形态）。
- 设备六件事缺一件。

## 2. 原版机制核实

### 2.1 单塔

`rulesmd.ini` `[PrismShot]`：Damage=120、ROF=45（RA2 为 60）、Range=8、Projectile=InvisibleHigh、Warhead=PrismWarhead、IsLaser、IsHouseColor、LaserDuration=15。单体、即时命中。`[PrismWarhead]` 只有 Verses 与 InfDeath，**没有 CellSpread / PercentAtMax**，即无溅射。

### 2.2 支援合束（`PrismSupportBeam` 逻辑，ModEnc）

- 主塔开火时，以副武器 `[PrismSupport]` 的 Range=8 为半径，搜索最多 `PrismSupportMax=8` 座 `PrismType` 同类塔。
- 支援塔向主塔 `PrimaryFireFLH`（炮口）发支援激光（LaserThickness=3、IsHouseColor、持续 `PrismSupportDuration=15` 帧），**不向目标开火**。
- 支援塔发射后 `PrismSupportDelay=45` 帧内不能开火、也不能支援别的塔。
- 支援光束零伤害（DummyWarhead）；全部伤害由主塔增强光束结算。
- 不链式。
- 代价：相邻塔群被占用后只能集火一个目标。

伤害公式（线性加算）：

```
最终伤害 = 主武器伤害 × (1 + 支援塔数 × PrismSupportModifier)
PrismSupportModifier = 150%
120 → 300 → 480 → 840 → 1560   （N = 0, 1, 2, 4, 8）
```

### 2.3 原版无「合束增粗」与「溅射」

- 原版没有随支援数增粗的规则参数；观感增强来自多道支援光束叠加。
- 散射 / 分光是光棱坦克三星 `[SuperComet]` 的能力（5 条分光各 50%），光棱塔没有。
- 因此「增粗」与「扩散」都是 **mod 扩展**【作者决议】，按扩展设计实现，不冒充原版。

### 2.4 视觉采样

- 待机帧：cnc.fandom `Prism_tower_animation_3.gif`，19 帧 172×160，镜组旋转、能量柱明暗变化；塔高约占画面 64%。
- 开火：Ares 预发布截图 640×480，光束细直，核心 `#FBE5FF`、内缘 `#E8C8F8`、外缘 `#D8C0D0`，宽约塔高 4%（2~3 px / 102 px）。
- 多塔：塔顶之间淡紫细连线 = 支援光束。

## 3. 规则

### 3.1 设备基础数值【实现裁定】

| 字段 | 值 | 依据 |
|---|---|---|
| ID | 99007 | 99xxx 预留段；99005 / 99006 已用 |
| ResName | `P_PrismTower` | |
| 名称 | 光棱塔 / 光棱塔包裹 | |
| Attack | 40 | 单发最高（箭塔 14、线圈 24） |
| AttackInterval | 1.8 s | 比线圈 2.2 快（原版光棱塔 ROF 比线圈快） |
| AttackRange | 9 | 全设备最远（线圈 6；2026-12-02 作者由 7 调为 9，支援半径随之 = 射程） |
| MaxHitTargets / BurstCount | 1 / 1 | 单体 |
| HitSlowRatio / HitSlowSeconds | 0 | |
| FurnitureHP | 150 | 比线圈 180 脆 |
| PowerCost | 8 | 待机耗电（线圈 5） |
| PowerCostPerHit | 30 | 每发一笔（线圈 20）；合束不额外扣 |
| MaxAttackers | 2 | 同线圈 |
| SelfDamagePerBite | 0 | 同线圈 |
| IsElectrical / ElectricalType | true / 1 | |
| SlotType | 10 | 防御位 |
| 解锁 | 防线 Lv4 | 同箭塔 / 线圈 |
| 配方 | 铁皮×3 + 木片×1 + 碎玻璃×4（20004×3、20005、20002×4）；LifeMin 120 | 比线圈多 2 碎玻璃（镜片） |
| defense_exp | 35 | |
| 被咬 | 全部僵尸可咬（`biteByAll: true`） | 同线圈 |

### 3.2 攻击方式【作者决议：按原版】

- 单体、直线光束、即时命中，伤害由官方 `FireDevice` 结算。
- N=0 / 1 时无溅射。
- 天赋照官方公式「攻击力 × (1 + 天赋比例)」叠在最外层。

### 3.3 支援合束【作者决议：按原版核实后的机制】

每发光棱塔开火时：

1. 主塔 = 本发开火的那座。
2. 支援候选 = 当前世界里已安装、未销毁、**不在支援锁定中**、与主塔**同层**（|Δy| ≤ 1.5 m）、水平距离 ≤ 9 格（= 射程，对应原版副武器 Range=8=主武器射程）的其他光棱塔。断电、损坏待修但还立着的照算（同线圈「存在就算」口径）。同层【实现裁定】：原版无楼层；跨层支援的光束会穿楼板，且主塔只能打本层目标，跨层支援等于把别层的塔叠进本层。
3. 按距离由近到远取最多 **8** 座（原版 `PrismSupportMax`）。
4. 本发伤害 = `Round(基础攻击 × (1 + 1.5 × N))`，N = 支援塔数；取整 AwayFromZero。
5. N 座支援塔各向主塔射一道支援光束（视觉），并进入 **1.8 s 支援锁定**（= 攻击间隔，对应原版 `PrismSupportDelay` = ROF）。
6. 锁定期间：该塔不能开火（官方 `FireDevice` 被跳过，不耗电）、不能作为其他塔的支援候选。
7. 不链式：支援塔不接受支援。
8. 伤害全部由主塔结算；支援塔本发不扣电（原版支援不额外耗电）。
9. 合束是瞬时状态：不写配置行、不写组件、不进存档、不显示悬停。

伤害表（基础 40）：

| 支援塔 N | 总塔数 | 本发伤害 | 倍率 |
|---|---|---|---|
| 0 | 1 | 40 | ×1.0 |
| 1 | 2 | 100 | ×2.5 |
| 2 | 3 | 160 | ×4.0 |
| 3 | 4 | 220 | ×5.5 |
| 4 | 5 | 280 | ×7.0 |
| 8 | 9 | 520 | ×13.0 |

### 3.4 扩散【作者决议：mod 扩展】

- 触发：N ≥ 2（主 1 + 支援 2，共 ≥3 塔）。
- 范围：以主目标命中点为圆心、**半径 2 格**（直径 4 格；2026-12-02 由 1.5 调大）的水平圆。
- 对象：范围内全部丧尸，**主目标除外**。
- 伤害：每只各受 `Round(合束攻击力 × 0.4)`，**固定值，无距离衰减**。基数 = 合束后的攻击力 `40 × (1+1.5N)`，**不含天赋**——与作者给的「最高 520×40%」口径一致；天赋只叠在主目标伤害上。
- 楼层：与主目标同层（|Δy| ≤ 1.5 m）才命中，防隔层。
- 结算：直接调官方 `Zombie.TakeHpDamage(int)`，不过护甲 / 天赋；击杀、掉落、尸体走该方法内部逻辑。
- 经验：光棱塔不在经验名单，无交互。

扩散表：

| 支援塔 N | 本发总伤害 | 扩散伤害 |
|---|---|---|
| 0 | 40 | 无 |
| 1 | 100 | 无 |
| 2 | 160 | 64 |
| 3 | 220 | 88 |
| 4 | 280 | 112 |
| 8 | 520 | 208 |

### 3.5 开关【实现裁定】

- cfg `Defense.PrismTowerEnabled`（默认 true）：设备注入 + 模型供给 + 特效总门，语义同 `TeslaCoilEnabled`。
- cfg `Defense.PrismForwardingEnabled`（默认 true）：支援合束 + 扩散。false 时每发按 N=0 结算，无支援光束、无扩散、支援塔不被锁定。

## 4. 模型【实现裁定】

- **素材**：Ska-Ara《Red Alert 2 - Allied Prism tower》（Sketchfab，CC BY 4.0，9,700 面 / 5,778 顶点）。与线圈同作者同风格。已下载 `D:\Downloads\red-alert-2-allied-prism-tower.zip`（180 MB）：`source/model.zip` 内 `model/model.dae` + 21 张贴图。
- **实测结构**（解包解析）：单节点 `Object005` 下三个 `instance_geometry`，按材质分子网格，Unity 导入后应为三个子 MeshRenderer：

  | 子网格 | 顶点 / 面 | 归一高度（总高 4.2 m） | 内容 |
  |---|---|---|---|
  | 1001 | 4,438 / — | 0 ~ 2.18 | 底座 + 能量柱框架 + 下环，最宽（底座含四脚直径 ≈ 2.9 m） |
  | 1002 | 5,586 / 4,602 | 2.13 ~ 4.20 | 螺栓环（2.13~2.5）+ 标志环（2.5~2.9）+ 镜组框架（2.9~4.2） |
  | 1003 | 624 / 420 | 0.63 ~ 4.14 | 透明件：玻璃柱（1.05~1.7，288 面）+ 镜片（3.15~4.14，132 面），两段之间无跨界三角 |

  单位 0.0254 m，节点矩阵含 Z-up→Y-up 旋转与非等比缩放；Unity 导入后的实际值以 `DumpParts` 为准。
- **贴图**：三组各 7 张（albedo / normal / roughness / metallic / AO / emissive / opacity），normal 最大 28 MB。打包只保留 7 张：1001、1002 的 albedo + normal（1024）+ AO（512），1003 的 albedo（512）；玻璃透明度用统一 α0.55，不接 opacity 贴图。其余不进 bundle。
- **导入**：解压到 `_tools/EGAssets/Assets/PrismTowerExternal/`（独立目录，不在其中执行脚本）。
- **归一化**：总高 4.2 m、根在原点、+Y 向上；安装缩放 **0.50** → 世界高 2.1 m（箭塔 1.9、线圈 2.3）。底座含四脚直径 1.92 m（占高 46%）→ 安装后 0.96 m，恰在一格内。
- **锚点**（按子网格区间推算，导入后 `DumpParts` 覆盖）：镜组中心 ≈ 3.65、光束出射点 ≈ 3.95、玻璃柱 1.05~1.7、底座顶 ≈ 1.0。
- **镜组旋转**【实现裁定】：打包时按高度切分——1003 在 y=2.5 切（0 跨界三角）、1002 在 y=2.9 切（按三角形质心归属，跨界三角在框架与标志环接缝处），上段（镜组框架 + 镜片）组成 `MirrorRig`，运行时绕 Y 轴 10°/s；螺栓环、标志环、玻璃柱静止。离线出图后看接缝；不接受则退化为只做亮度呼吸。不叠加程序化镜片。
- **根契约**：`DeviceModel.Finalize(inst, Shape(box 2.0×4.2×2.0, center (0,2.1,0), headBarY 4.6, centerY 2.0), "prism", out _)`——罩体只罩中心圆柱（安装后 1.0 m = 1 格），不罩四脚。先于挂特效。
- **图标**：`EGPrismTower.BuildIcon` 3/4 俯视 1024 透明底 → `make_icon.py` 裁 256 → `Resources\eg_prism_tower.png` → csproj EmbeddedResource → `ModDevices.EnsureIcon` 落盘。
- **Bundle**：`endlessguard_prism`（prefab + 模型材质 + Fx 材质），`ChunkBasedCompression` / `StandaloneWindows64`，不含自定义 MonoBehaviour。

## 5. 特效【实现裁定；形态数值可由作者在选型图上改】

### 5.1 待机

- 镜组旋转 10°/s（模型可分时）。
- 能量柱 + 镜面亮度 2 s 周期 ±20% 呼吸（材质克隆，每塔一份；线圈经验 emissive 不可靠，走颜色克隆）。
- **实机修正（2026-12-02）**：暗玻璃上只改反照率看不出变化，待机等于没有——能量柱辉光 + 镜面辉光片改用 bundle 自带的
  additive 材质做透明度呼吸（不依赖场景模板材质的 emission 通道），材质呼吸保留。镜组节点经 `DeviceModel.Finalize`
  归入 `State01`，须按名递归查找（`Transform.Find` 只搜直接子节点，首版实机 `rig=False` 镜组不转）。
- 射程内有活丧尸时呼吸幅度 +50%（警戒，同线圈 `_alert`）。

### 5.2 开火（0.5 s）

| 时段 | 效果 |
|---|---|
| 0~0.08 s | 镜组锁角；塔顶闪白球 0.12 m；竖直细光束（宽 2% 塔高）从底座升到塔顶 |
| 0.08~0.35 s | 主光束三层直线 ribbon：辉光 8% / 中带 4% / 核心 1.5%（占塔高），屏幕最小 8 / 4 / 2 px；颜色 `#D8C0F0` α0.45 / `#E8D0FF` α0.85 / `#FBE5FF` α1.0；直线微抖 ≤ 1 px，不做折线；命中白色球闪 0.35 m |
| 0.35~0.5 s | 核心先收，辉光淡出 |

- **增粗**：宽度 × (1 + 0.15N)，亮度 +8% / 档，命中闪光同比放大。配图 06 有全表。
- **支援光束**（N ≥ 1）：每座支援塔镜组 → 主塔镜组，淡紫 `#C8A0F0`，宽 = 主光束核心宽，持续到主光束结束。

### 5.3 扩散（N ≥ 2）

- **冲击光波**：命中点面向相机的圆环，`#D8C0F0` 加色 ZTest LEqual，0.35 s 由 0.2 格扩到判定半径（2 格），α 0.7 → 0；内圈白细环 72% 半径。
- **散射光束**：命中点 → 每个扩散目标躯干中心，宽 = 主光束 30%，0.12 s 淡出，末端小白闪。
- 光波半径 = 判定半径（2 格），视觉与判定一致：`PrismFxGeo.DiffusionRadius` 与 mod 侧 `PrismForwardMath.DiffusionRadius` 同值（共享源码两处须同步改）。

### 5.4 技术

- 复用 `TeslaFxGeo.Ribbon`、`TeslaFxRig` 的相机取用 / 像素尺寸（`PixelSize` 改 internal）；新增共享源码 `PrismFxGeo.cs`（直线光束点列、圆环网格、锚点常量）、`PrismFxRig.cs`（场景根、三层 ribbon 元素工厂、按镜组高度的像素宽度、玻璃材质副本）、`PrismFxPainter.cs`（`Breathe` / `DrawFire` / `Hide`）。
- 材质 `Fx_PrismCore.mat` / `Fx_PrismGlow.mat` / `Fx_PrismRing.mat` 打进光棱塔 bundle。
- 世界坐标 ribbon / 圆环挂场景根；呼吸壳挂模型下。
- 开火只跟 `PrismFired` 事件（与伤害同帧），不按计时器空放。
- 共享源码登记两处：csproj `<Compile Include>` + `selftest.ps1` 同步清单。
- 离线自测：`EGFxSelfTest` 加光棱塔用例，标定相机、真实 prefab、代理丧尸出图 `idle / fire_n0 / fire_n3 / shock`；`fx_review.py` 出与原版并排图和 GIF。

## 6. 机制与实现

### 6.1 四表注入

`PrismTower.cs` 照 `TeslaCoil.cs`：`Config_TowerDevice` / `Config_Furniture` / `Config_Item` / `Config_ProductionList` 四行 + `Config_DefenseLv.Lv4.unlock_recipes` 追加 99007。`FsmName="Agent/Furniture_TowerDevice"`、`RemoveFunc=[299]`、`MoveFunc=[1608]`、`FurnitureFunc=[9121,9122]`、`UseAction=100026004`、`BagResName="P_WoodBox_02"`、`PackageModel` 同线圈。`OnStep` 幂等 + 五 dict 哨兵。

### 6.2 模型供给

`ArrowTowerModel.SupplyCore` 加分流：path 含 `P_PrismTower` → `PrismTowerModel.Supply`（照 `TeslaCoilModel`：Arm → EnsureLoaded → Instantiate → ApplyMaterials → Finalize → AttachFx）。

### 6.3 设备总表

`ModDevices.All` 加 `Prism = new Def(99007, "eg_prism_tower.png", biteByAll: true)`。修理规则 `DeviceRepairRule` 按 `ModDevices.All` 自动登记，不改。

### 6.4 开火补丁（核心，与线圈路径不同）

新增 `PrismForward.cs` 内的 Harmony 补丁类 `PrismFirePatch`（prefix + postfix），挂 `TowerCombatManager.FireDevice(Furniture, TowerDeviceComponent, IReadOnlyList<long>)`——与现有 `FireDevicePatch` 同方法。

**Prefix**（`furniture` 为光棱塔时）：

1. 若 `furniture` 处于支援锁定 → **跳过官方开火**（返回 false），限流 trace；不动计时器。
2. 否则扫支援候选（§3.3），得 N 与支援塔列表。
3. 记 `baseAttack = device.Attack`；`device.Attack = Round(baseAttack × (1 + 1.5N))`。
4. 给每座支援塔写锁定 `lockedUntil = now + 主塔刚重掷的 CurrentIntervalSeconds − 0.1 s`（原版 `PrismSupportDelay=45 帧 = ROF`，支援塔恰在主塔下一发时解放）。
   > **实机修正（2026-12-02）**：首版用支援塔自己的名义 `AttackIntervalSeconds`（1.8 s）。官方每发前 `RerollAttackInterval`
   > 重掷带抖动的间隔，主塔实际间隔常短于 1.8 s → 下一发打过来时支援塔全在锁里 → `N=0` 落单射击、其余塔干等。
   > 模拟（抖动按 ±20% 假设）：修前 33~36% 的射击落单，修后 0%。
5. 置主目标捕获窗口：原方法执行期间第一次 `Zombie.TakeHpDamage` 的丧尸 = 主目标（`PrismHitCapturePatch`）。

> **实机修正（2026-12-02）**：`aliveIds` 是**全场存活丧尸清单**，不是本塔的受击目标（实际目标在官方方法内按射程裁定，
> `DeviceXpRuntime.FireDevicePatch` 头注早有实证）。首版按 `aliveIds[0]` 取主目标，光束 / 冲击光波 / 扩散伤害全落在
> 清单首元素（任意一只远处丧尸）身上。现与线圈 `CoilFired` 同口径。

**Postfix**（原方法正常返回时才跑）：

1. N ≥ 2 且开关开：取主目标逻辑位置（开火窗口内捕获的受击瞬间位；未捕获 = 闪避 / 无命中，本发不扩散、不显示）→ 枚举丧尸 → 范围内（≤ 2 格、同层、非主目标）逐只 `TakeHpDamage(Round(boosted × 0.4))`，记录位置。`boosted` 不含天赋。扩散自身的 `TakeHpDamage` 在窗口关闭后调用，不进捕获。
2. raise `PrismFired`（§6.6）。

**Finalizer**（任何路径都跑，含原方法抛异常时——Harmony 在原方法抛异常时不跑 postfix）：`device.Attack = baseAttack`。这是还原的唯一落点；postfix 不负责还原。

**顺序**：不挂 `[HarmonyBefore]` / `[HarmonyPriority]`。已论证顺序无关：光棱塔不在经验名单，`FireDevicePatch.Postfix` 读到的 `Attack` 只影响被 `Award` 丢弃的 xp；`DeviceFired` 由 `ArrowTowerFx` 按家具 id 查表忽略；锁定跳过时无论两个 prefix 谁先，另一个的状态都无害。

**锁定表**：`Dictionary<long furnitureInstanceId, float lockedUntilTime>`；按时间过期，场景卸载不清理也安全；超 256 条清空。

**官方计时器**：跳过 `FireDevice` 后官方何时复位 `AttackTimerSeconds`（+0x7C）需反汇编 `TowerCombatManager.TickDevices` 核实。两种结果都接受（丢一发 vs 锁定结束立刻补发），记入 DESIGN。

### 6.5 扩散伤害

- `Zombie.TakeHpDamage(int)` @0x318DA60 是公共扣血入口（燃烧瓶、尖刺反伤、残骸撞击都走它），直接调用，不挂不改。
- 现有 `ZombieTakeHpDamagePatch` 只在线圈开火窗口内记录（`CoilFire`）；光棱塔不开线圈窗口，互不干扰。
- 主目标位置：开火窗口内捕获的受击丧尸 `TransformComponent.Position`（见 §6.4 实机修正）。
- 范围内丧尸：`GetAllAgent()` → `Zombie` → `!IsDead` → `|dxz| ≤ 2` → `|dy| ≤ 1.5` → id ≠ 主目标。
- 每只一次；同帧多只致死互不影响。

### 6.6 事件

```csharp
internal sealed class PrismFireEvent            // 回收对象，处理器当帧读完、不得持有
{
    internal long MainId;                       // 主塔家具 InstanceId
    internal Vector3 Target;                    // 主目标躯干中心（prefix 快照）
    internal int SupportCount, TotalDamage;     // TotalDamage = 合束攻击力，不含天赋
    internal readonly List<long> SupporterIds = new();
    internal readonly List<Vector3> SupporterOrigins = new();   // 各支援塔逻辑位
    internal readonly List<Vector3> DiffusionTargets = new();   // 各扩散目标躯干中心
}
public static event Action<PrismFireEvent> PrismFired;
```

`PrismTowerFx`（挂模型根）订阅：只有主塔（`MainId` 的 show 模型 = 本组件所在模型）绘制，且**主塔统一画全部元素**——主光束、各支援光束（支援塔镜组 → 主塔镜组）、冲击光波、散射光束。支援塔侧不绘制（免掉一次归属判定，全部光束在同一个场景根下）。

### 6.7 经验 / 悬停 / 线圈联动

- 光棱塔不在经验名单（`DeviceXpMath.IsTrackedDevice` 不含 99007），无 XP、无派生等级行、无等级悬停；`Award` 对它是空操作。
- 无常驻联动状态，不注册 `DeviceHoverContent` 来源。
- `CoilLink` 不动：它只认 `TeslaCoil.Id`。
- `FireDevicePatch.Postfix` 照常对光棱塔 raise `DeviceFired`；`ArrowTowerFx` 按 id 查表，不命中即忽略。

## 7. 方案对比

### 7.1 合束伤害落点

| 方案 | 做法 | 取舍 | 结论 |
|---|---|---|---|
| A. 写配置行 + `OnInit`（线圈路径） | 台数变 → 改行 → 官方重读 | 常驻状态，表达不了「只有主塔输出、支援塔被占用、每发 N 不同」；写行是全局的 | 否 |
| B. 每发临时写组件 `Attack` | prefix 写、postfix 还原 | 精确到每发每塔；mod 短暂成为组件值写入方，但窗口只在一次 `FireDevice` 调用内且必然还原 | **选** |
| C. 扣血处乘（挂 `Zombie.TakeHpDamage`） | 按来源乘 | 要识别伤害来源；违背公共扣血入口零接触 | 否 |

### 7.2 支援塔空转

| 方案 | 取舍 | 结论 |
|---|---|---|
| A. prefix 返回 false 跳过 `FireDevice` | 不耗电、不结算；计时器行为待核 | **选** |
| B. 临时 `Attack=0` 让官方空跑 | 官方照常扣电 30 / 发 | 否 |
| C. 不锁定（偏离原版） | 塔群各打各的 + 合束，DPS 翻倍，失衡 | 否 |

### 7.3 扩散伤害

| 方案 | 取舍 | 结论 |
|---|---|---|
| A. postfix 直接 `TakeHpDamage` | 固定值、不过护甲、与主伤害同帧 | **选** |
| B. 临时 `MaxHitTargets` 让官方多目标 | 官方按目标逐个全额结算，不是「40% 给周围」 | 否 |
| C. 配置表的范围字段 | 本游戏塔设备配置无此字段 | 否 |

### 7.4 特效光源

| 方案 | 结论 |
|---|---|
| A. 复用 TeslaFx 共享源码，新增 `PrismFxGeo` / `PrismFxPainter` | **选**（同一份源码离线自测 = 实机） |
| B. Unity `LineRenderer` | 线宽不随像素密度、无横截面衰减、离线自测无法复现 | 否 |
| C. 粒子系统 | 直线光束不适合；线圈已否 | 否 |

## 8. 代码结构【实现裁定】

实施顺序：先做不依赖模型的部分（`PrismForwardMath` + 单测、`PrismForward` 补丁、`PrismTower` 四表注入、cfg），模型文件到位后再做 bundle / 供应 / 特效 / 自测出图。

| 文件 | 职责 | 预估行数 |
|---|---|---|
| `PrismTower.cs`（新） | 四表注入 + Lv4 解锁 + 哨兵 | < 300 |
| `PrismTowerModel.cs`（新） | bundle 加载 / 供应 / 材质 / Finalize / 挂特效 / 镜组旋转 | < 260 |
| `PrismTowerFx.cs`（新） | 运行时组件：订阅 `PrismFired`、待机呼吸、状态机 | < 250 |
| `PrismForward.cs`（新） | Harmony prefix / postfix：支援扫描、Attack 写还原、锁定表、扩散、事件 | < 300 |
| `PrismForwardMath.cs`（新） | 纯数值：合束伤害、扩散伤害、增粗倍率、候选排序 | < 80 |
| `ModShared/PrismFxGeo.cs`（新） | 直线光束点列、圆环网格、锚点常量 | < 200 |
| `ModShared/PrismFxRig.cs`（新） | 台架：场景根、三层 ribbon 元素工厂、圆环 / 面片工厂、像素宽度换算（按镜组高度）、玻璃材质副本 | < 200 |
| `ModShared/PrismFxPainter.cs`（新） | `Breathe` / `DrawFire` / `Hide` | < 300 |
| `_tools/EGAssets/Assets/Editor/EGPrismTower.cs`（新） | `DumpParts` / `BuildBundle` / `BuildIcon` | < 250 |
| `ArrowTowerModel.cs`（改） | `SupplyCore` 分流 | +5 |
| `ModDevices.cs`（改） | `All` 加 Prism | +1 |
| `EndlessGuardPlugin.cs`（改） | cfg ×2、`GuardTicker` 加 `PrismTower.OnStep`、挂 `PrismFirePatch` | +10 |
| `DeviceRepairRule.cs` / `DeviceXpRuntime.cs` / `CoilLink.cs` | 不改 | 0 |
| `SurvivalLog.EndlessGuard.Tests/PrismForwardMathTests.cs`（新） | 单测 | < 150 |

## 9. 配置与文档

- cfg：`Defense.PrismTowerEnabled`、`Defense.PrismForwardingEnabled`，默认 true。
- `DESIGN.md`：§1 加功能 8；§2 加 2.10（原版机制证据 + 实现机制）；§3 代码表；§4 cfg 表；§8 挂点（`FireDevice` 已有，备注第二个补丁；`Zombie.TakeHpDamage` 由 `PrismForward` 直接调用、非 Harmony）；§9 迭代清单。
- `README.md` / `CHANGELOG.md`：按现有格式补条目。
- `suite/tools/gamekb/moddeps.json`：EndlessGuard 的 harmony 列表备注 `FireDevice` 多一个 `PrismFirePatch`；apis 备注 `Zombie.TakeHpDamage` 直调。
- 署名：**已加**——`README.md`、`ReleaseREADME.md`（发版包内的 README，`release.ps1` 复制）、`SurvivalLog.EndlessGuard/README.md` 三处；磁暴线圈的署名此前缺失，一并补上。
- 版本号由作者定。

## 10. 验证

单测（只跑新增 `PrismForwardMathTests`）：

- N=0..8 伤害表 40 / 100 / 160 / 220 / 280 / 340 / 400 / 460 / 520。
- 扩散：N<2 为 0；N≥2 = Round(total × 0.4)。
- 增粗倍率 1.0 / 1.15 / 1.30 / 1.45 / 1.60 / … / 2.20。
- 候选排序：按距离升序、排除自身、排除锁定、封顶 8。
- 基础攻击 ≤ 0 原样返回。

离线自测：几何断言（ribbon 顶点数与索引数、圆环内外半径）；出图 `idle / fire_n0 / fire_n3 / shock` 与原版帧并排；自审后才给作者出候选选型图。

实机（作者操作；实现方交付构建、单测结果、trace 自证行和下面清单，不自行报「修好」）：

1. 模型：造出来装上，外观与出图一致；六件事逐项（点选、悬停耐久、修理、搬动拆除、藤蔓、被咬掉血）；制作台图标。
2. 单塔：伤害 40，无支援光束、无扩散；trace `[Prism] fire N=0 atk 40→40`。
3. 两塔相距 ≤ 7：A 开火时 B 出支援光束、A 光束增粗 ×1.15、伤害 100；B 在 1.8 s 内不开火；无扩散。
4. 三塔：伤害 160，冲击光波 + 散射光束出现，范围内丧尸各掉 64；范围外、隔层不掉。
5. 相距 > 7 或隔层的塔不参与。
6. 锁定释放：拆掉主塔后，原支援塔 2 s 内恢复自主开火。
7. 开关：`PrismForwardingEnabled=false` 后下一发起 N=0，无支援光束、无锁定。
8. 回归：线圈联动、箭塔、电锯、尖刺反伤、燃烧瓶伤害不变；`[Coil]` trace 正常。
9. 读档：塔群读档后合束正常，锁定表无残留。
10. 卸载：删 dll 读档无异常（零存档写入）。

trace 行：

- `[Prism] tables injected 99007 + defenseLv4 unlocked`
- `[Prism] contract: ShowState=ok ModelAnimator=ok(...) NavMeshObstacle=ok HeadBar/CenterPoint=ok`
- `[Prism] model supplied #n pos=… scale=…`
- `[PrismFx] init ok pos=… scale=…`
- `[Prism] fire N=<n> atk <base>→<boosted> sup=<ids> diff=<count>`
- `[Prism] skip locked id=`
- `[Device] icon file written: …eg_prism_tower.png`

## 11. 风险与未知

- **Unity 导入结果未验证**：结构已从 dae 解析（三个子网格、高度区间），但导入后是否确为三个子 MeshRenderer、缩放与法线是否正确，首件事 `DumpParts`。
- **镜组切分接缝**：1002 在 y=2.9 按质心切分，跨界三角在框架与标志环接缝处，离线出图核对；不接受则退化。
- **底座宽度**：dae 原始坐标横向缩放只有纵向的 66%，按原始坐标估的 2.9 m 直径是错的；Unity 导入实测 1.92 m（占高 46%，RA2 原版约 40%），安装后 0.96 m 恰在一格内。
- **官方计时器复位位置未核**：影响支援塔「丢一发」还是「锁定后立刻补发」；两种都接受，但要记入 DESIGN。
- **Finalizer 在 IL2CPP HarmonyX 下的行为**：原方法抛异常时 finalizer 必跑、postfix 不跑——实现时在类头记实；若实机发现 finalizer 未被调用（`Attack` 残留），退路是 postfix 也做一次幂等还原。
- **扩散绕过官方受击流程**：丧尸受击硬直 / 击退 / 音效是否触发待实机看；不触发可接受。
- **支援塔锁定期间被摧毁**：锁定表残留至过期，无影响。
- **多塔同帧开火**：Unity 单线程，`FireDevice` 串行调用，前一座 postfix 已还原，无重入。
- **实机色调映射**会把饱和紫冲淡：颜色以实机截图微调，不以离线图为准。
- **扩散半径**决定覆盖数：常量 `PrismForwardMath.DiffusionRadius`（2026-12-02 作者定为 2 格，原 1.5）。
- **悬停名字与藤蔓（实机根因，2026-12-03）**：官方 `Furniture.CanShowOnHit` 只在「配置行绑定了家具事件 / 剧情激活 / 操作按钮非空」时放行悬停名字与 Alt 选中；mod 设备没有事件，光棱塔满血时唯一常驻按钮是「移植藤蔓」，装上后按钮消失 → 悬浮 / 选中无反应（官方设备装藤蔓正常）。修法 `ModDeviceHover`：对已显示、区域已解锁的 mod 设备放行。
- 游戏更新改了 `FireDevice` / `TakeHpDamage` 签名：对应补丁或调用失败并写 trace，表现为合束不生效或无扩散，不会错乱。

## 12. 留给实现者

- 锁定表的键与清理时机。
- 候选扫描照抄 `CoilLink.CoilsInPlay` 一份按 99007 过滤的枚举。
- 支援光束起点高度（支援塔镜组）用 `DumpParts` 实测值。
- 圆环网格分段数（32 段够）。
- 呼吸用颜色克隆还是 `RenderPulse` 队列（箭塔先例）。
- trace 文案与限流阈值。
- 文件若超出预估行数，按职责再拆。
