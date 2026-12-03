# 磁暴线圈联动增伤 + 悬停弹窗 buff 显示 设计方案

日期：2026-11-29 · 状态：**已定稿（作者 2026-11-29 批准：要求出实施计划）** · 目标 mod：SurvivalLog.EndlessGuard

> 标【作者决议】的是作者已拍板的内容；标【实现裁定】的是写方案的人替作者做的选择，可随时推翻。
>
> **2026-12-02 起联动增伤不再提供开关**：`Defense.CoilLinkEnabled` 已在 v1.8.0 发版准备时移除，联动常开（2026-12-03 作者再次确认「不要开关」）。本文 §2.4 的开关条目、§4 的「开关关闭」路径、§9 的 cfg、§10 验证第 7 条作废。

## 1. 背景与目标

磁暴线圈（99006）目前是一台独立的单体输出设备。本方案给它加一条规则：**在场线圈越多，每一台的伤害越高**，并让玩家**鼠标悬停线圈时直接看到当前联动状态**。

1. 联动增伤：按在场台数分档提高线圈伤害。
2. 悬停弹窗 buff 显示：在官方悬停弹窗里多一行联动信息，且必须稳定显示。

### 非目标

- 不做范围判定。作者原话："先不用管范围。只要存在就算。"
- 不动官方的伤害公式和扣血逻辑。
- 不在每次开火前后做任何计算、写入、还原。
- 不写存档。
- 不把线圈纳入经验升级系统。
- 不做常驻浮标、线圈之间的连线特效、面板里的联动显示。
- 不改 `DeviceXpHover`（现有悬停 trace）。

### 反目标（做成了也算失败）

- buff 行和官方弹窗来回切换或闪烁。
- 倍率残留（拆掉后还生效）或叠乘（越打越高）。
- 影响线圈以外的任何伤害：电锯、箭塔、尖刺反伤、燃烧瓶、残骸撞击。
- 拆掉 mod 后存档异常。

## 2. 规则

### 2.1 计数【作者决议】

- 在场的磁暴线圈有几台就算几台，不看距离、楼层。
- 封顶 5 台。
- 所有线圈共用同一个档位。

"在场"的判定【实现裁定】：当前世界里已安装的线圈家具，且未销毁。

- 未拆封的"磁暴线圈包裹"不算，它是物品不是家具。
- 断电、损坏待修但还立着的线圈照算，"存在就算"。
- 已落地未完工、正在安装的线圈照算。
- 销毁的不算。

### 2.2 档位【作者决议】

| 在场台数 N | 1 | 2 | 3 | 4 | 5（及以上） |
|---|---|---|---|---|---|
| 伤害倍率 | ×1.0 | ×1.2 | ×1.5 | ×2.0 | ×3.0 |
| 相当于 | 100% | 120% | 150% | 200% | 300% |
| 线圈单发攻击（基础 24） | 24 | 29 | 36 | 48 | 72 |

- 只有 1 台时没有 buff。
- 拆掉一台就降档，只剩 1 台时 buff 消失。

### 2.3 增伤落点【作者决议】

- 不在扣血处乘。扣血是官方公共逻辑，不动。
- 也不每次开火前临时改、开火后还原，频率太高。
- **buff 生效时计算一次并写入攻击力，失效时还原。**线圈开火时官方读到的就是已经含 buff 的攻击力，之后的天赋、选目标、闪避、扣血全是官方原样。

### 2.4 细节【实现裁定】

- 生效与失效的识别：沿用现有每 2 秒一次的巡检，台数变了才算一次、写一次。台数不变时什么都不做。识别延迟最长 2 秒。
- 取整：四舍五入、远离零，与本仓 `Math.Round(..., AwayFromZero)` 约定一致。
- 天赋：官方公式是"攻击力 × (1 + 天赋比例)"，buff 在攻击力里，天赋照常叠在最外层。
- 连发数、攻击间隔、射程、目标数、耗电的配置值都不变。
- 经验：线圈不在经验名单里，无交互。本功能不受 `Defense.XPEnabled` 影响。
- 开关：新增 cfg `Defense.CoilLinkEnabled`，默认 true。false 时按"失效"还原。
- 档位数值写死在代码里，不进 cfg。

## 3. 机制证据

反汇编 11-19 知识库版，并与实机 11-26 构建逐指令归一化比对，35 个相关方法全部一致；另对实机现行版直接反汇编核对。下文地址为实机 11-26 RVA。

### 3.1 官方 buff 的做法

- buff 是常驻状态。`BuffComponent` 持有生效列表，加 buff 入列表，到期或移除时出列表。
- 加成在生效时落到数值上，失效时撤回。角色属性由 `AttributeComponent` 分层保存（基础值、强化值、条件值），`GetTotalValue` 在读取时把各层合计。
- 派生数值带缓存。`BuffComponent.GetTalentEffectRatio` @0x30BBC00 先查 `talentRatioCache`，命中直接返回；未命中才遍历生效列表算一次并写回缓存。
- 开火代码只读当前值。`TowerCombatManager.FireDevice` @0x290BE40 每次调用 `GetTalentEffectRatio` 读的是缓存。全链没有"攻击前写入、攻击后还原"的动作。
- `Zombie.TakeHpDamage(int)` @0x318DA60 是公共扣血入口，燃烧瓶、尖刺反伤、残骸撞击都走它。不挂、不改。现有 `ZombieTakeHpDamagePatch` 只读记录受击目标，保持只读。

### 3.2 线圈攻击力的来路

- `FireDevice` 开头直接读组件的攻击力字段（+0x44），乘连发数，再按官方方式乘天赋比例并取整。全程不写攻击力。
- 组件攻击力只有一个官方写入方：`TowerDeviceComponent.OnInit(int furnitureConfigId)` @0x30CC820。它从配置行重快照全部数值，包括攻击力；同时重掷攻击间隔的随机抖动、重读间隔天赋，并把开火计时器（+0x7C）复位。方法内没有事件注册，可以重复调用。本仓升级路径已在运行中调用它（`DeviceXpRuntime.ReinitFromRow`）。
- 所以"改配置行的攻击力，再让官方 `OnInit` 重读"就能让官方自己把含 buff 的值写进组件。这是 fixwave2 定下的架构：官方是组件值的唯一写入者，mod 只改官方读哪一行配置。

### 3.3 悬停弹窗

- 悬停弹窗是 uGUI 头条 `FurnitureHeadBar`，不是 WebUI。
- 鼠标悬停：`Furniture.OnShowName` @0x3153BC0 → 通知 1019 → `ShowHp(hp, max, showName: true)` @0x3040070 → `Obj_Name` 激活。
- 离开悬停：通知 1013 → `Furniture_HideHeadBar` @0x2FBC140 → `HideHp` → `Obj_Name` 失活，并用配置行名字重置名字。
- 名字存储 `_baseName` 有三个写入方（`SetName`、`SetDisplayName`、`SetCustomName`），都从配置行名字或玩家自定义名重新推导。旧方案"官方推完再补推"被这些重置冲掉，这是"来回切换"的根因。
- 防御位（`SlotType=10`）头条固定为紧凑样式：`Obj_Name` 上有 `CanvasGroup` 透明度 0.5，缩放 0.7（`SetTowerDeviceCompactStyle` @0x303F3F0，仅建条时调用一次）。
- 官方先例：`EnsureTagRow` @0x3038F40 在 `Obj_Name` 下动态建节点；`NewTagRowText` @0x303B450 用 `Instantiate(Text_Name.gameObject)` 克隆名字文本后改属性（关 BestFit、字号 16、横纵溢出均为 Overflow、居中、改颜色）。

### 3.4 interop 可达性

实机 interop 用 mdump 实测，以下成员均公开可用：

- `TowerDeviceComponent`：`Attack`、`OnInit(Int32)`。
- `ConfigManager._Config_TowerDevice_Dict` 及行字段 `Attack`（本仓已在用）。
- `FurnitureHeadBar`：`Obj_Name`、`Text_Name`、`ShowHp(Int32,Int32,Boolean,Int32)`、`OnLogicUpdate(Single)`。
- `BaseHeadBar`：`showInstanceId`。
- `AgentModel`：`logicInstanceId`。
- uGUI：`Object.Instantiate(Object, Transform, bool)`、`RectTransform` 的 `anchorMin/anchorMax/pivot/anchoredPosition/sizeDelta`、`Text` 的 `text/fontSize/alignment/horizontalOverflow/verticalOverflow/resizeTextForBestFit/supportRichText/preferredHeight`、`Graphic.raycastTarget`、`CanvasGroup.ignoreParentGroups`、`GameObject.activeInHierarchy`、`Time.unscaledTime`。

## 4. 方案 A：联动增伤

### 4.1 状态

`CoilLink` 只保存一个数：**当前已写入的档位** `AppliedTier`，初值 1。它就是"buff 现在是否生效、生效到哪一档"的唯一事实，伤害和悬停行都读它。

### 4.2 识别

- `CoilLink.OnStep()` 由现有 `GuardTicker` 每 2 秒调用一次，排在 `TeslaCoil.OnStep` 之后。
- 每步枚举在场线圈数 N，查档位 T。T 等于 `AppliedTier` 时进入 4.4 的漂移核对，否则进入 4.3。
- 世界未就绪（主菜单、读档半程）时整步跳过，口径同 `DeviceXpRuntime.AgentsListReady`。
- 线圈不在经验名单里，`DeviceXpRuntime.DevicesInPlay` 枚举不到它，需要自带一个按线圈 ID 过滤的枚举，写法照抄。

### 4.3 写入与还原（仅档位变化时）

1. 行：把 `Config_TowerDevice` 里线圈那一行的攻击力写成 `Round(基础攻击 × 倍率(T))`。T 为 1 时就是还原成基础攻击。
2. 组件：对每台在场线圈调用官方 `TowerDeviceComponent.OnInit(99006)`，由官方从行里重读攻击力。
3. 记下 `AppliedTier = T`，打一行 trace。

之后新落地的线圈不用管：官方建组件时读到的行已经是含 buff 的。

基础攻击必须单源：把 `TeslaCoil.InjectTower` 里写死的 24 提成常量，`TeslaCoil` 和 `CoilLink` 都引用它。

### 4.4 漂移核对（每步，零写入是常态）

- 行的攻击力不等于期望值：官方重建配置表后 `TeslaCoil.Inject` 会把行拍回基础值。重写行即可，已在线圈不受影响。
- 某台线圈组件的攻击力不等于期望值：对这一台调 `OnInit`。只会在上面那个窗口期里新建的线圈上出现。

### 4.5 开关

- `CoilLinkEnabled` 关闭：下一次巡检按 T 等于 1 走还原，2 秒内生效。
- 总开关关闭：沿用全 mod 现有约定，巡检停、本局已生效的档位保留、重启后干净。`GuardTicker` 在总开关关闭时整段不跑，本功能不为它开例外。

### 4.6 为什么稳

- 组件值的写入方仍然只有官方的 `OnInit`。mod 只写配置行，行是进程内存态。
- 没有每发动作，没有"改了再改回去"，不存在两个写入方抢同一个值。
- 台数不变时什么都不发生。整局只在放、拆、损毁线圈时各写一次。
- 官方任何时候重建组件（读档、修理、重进）读到的行都已经是含 buff 的值，不需要补贴。
- 不写存档，`AgentConfigId` 不变，拆 mod 无痕。组件攻击力本身也不进存档，塔设备的存档数据只存开火计时器 `TowerAttackTimerSeconds`。

### 4.7 代价与可见副作用

- 识别延迟最长 2 秒。线圈攻击间隔本身是 2.2 秒，最多有一发按旧档位结算。
- 档位变化那一刻，全部线圈的开火计时器被官方 `OnInit` 复位一次，各最多延后一发。只发生在放、拆、损毁线圈时。
- 面板或图鉴里凡是读这一行攻击力的地方，数字会随档位变化，等于当前实际值。

### 4.8 备选（未选）

直接写各线圈组件的攻击力，并挂 `OnInit` 后缀在官方重置后补贴。好处是档位变化不动计时器、面板数字不变。代价是 mod 成为组件值的第二个写入方，违背 fixwave2 的原则，还要自己维护"哪些线圈被改过"。

### 4.9 trace

- 写入或还原时打一行，例如 `[Coil] link N=3 ×1.5 atk 24→36 reinit=3`。
- 漂移修复时打一行，带 `fix` 字样。稳态整局零输出。

## 5. 方案 B：悬停弹窗 buff 显示

> 【2026-11-29 修订】作者实机反馈：后期会叠加其他状态 / buff，悬浮大字观感差。本节「文本节点」已改为 **buff 图标行**（单个图标 + `Lv.N`，排在名字与耐久条之间；内容来源改输出 buff 条目），现行实现见 `SurvivalLog.EndlessGuard/DESIGN.md` §2.9 第 5 点。以下保留为原设计记录。

### 5.1 结构

- `DeviceHoverContent`（内容来源注册表）：以后想往弹窗里加内容，注册一个"内容来源"即可。输入家具，输出若干行文本。
- `DeviceHeadBarExt`（弹窗扩展）：在官方头条里维护我方文本节点，把内容来源的输出写进去。
- 联动内容来源：本方案的第一个使用者，输出联动行。它只读 `CoilLink.AppliedTier`，不做任何计算。

### 5.2 文本节点

- 位置：`Obj_Name` 的子节点。官方碰不到它，显隐自动跟名字走。
- 创建：克隆官方名字文本（`Instantiate(Text_Name.gameObject, Obj_Name.transform, false)`，或克隆后 `SetParent(…, false)`），继承字体、材质、描边或阴影、层，再改属性。
- 登记时机：悬停显示防御设备（官方四件套、箭塔、线圈）的名字时，该头条进入登记表。普通家具不登记。
- 创建时机：登记表中某头条第一次算出非空内容时创建节点，之后复用。内容为空时不建节点，所以普通家具、无 buff 的设备都不会产生节点。
- 清理：头条销毁则节点随之销毁，登记表按"头条已销毁"清理。

属性【实现裁定】：

| 项 | 值 | 理由 |
|---|---|---|
| 锚点 / 枢轴 | 上边中点 / 下边中点 | 叠在名字上方 |
| 位置 | 名字上方 4px | 首装取证后可调 |
| 宽度 | 240 | 单行居中 |
| 高度 | 随文本实际高度 | 多行时自动撑开 |
| 自动缩放 | 关 | 同官方先例 |
| 横 / 纵溢出 | Overflow / Overflow | 永不折行、不截断 |
| 字号 | 取 `Text_Name.fontSize`，不比名字小 | 保证可读 |
| 对齐 | 居中 | 同官方标签行 |
| 颜色 | 金色 `#FFC94D` | 作者此前给等级信息选过金色；深色场景下亮度对比高 |
| 透明度 / 缩放 | 继承官方（0.5 / 0.7） | 与名字观感一致 |
| 射线检测 | 关 | 不干扰游戏的点击与悬停判定 |

设计依据：字号不小于名字（可读性）、单行不折行（紧凑标签）、状态不靠颜色单独表达（文字本身说全台数和加成）。

### 5.3 联动行

- 文案：`联动 3 台 · 伤害 150%`。台数封顶显示 5。【作者决议 2026-11-29 实机更正】显示相对原伤害的总量（2 台 120% / 3 台 150% / 4 台 200% / 5 台 300%），不显示增量；此前的 "+50%" 写法是实现裁定，已推翻。
- 显示条件：悬停的是线圈、线圈未销毁、开关开、`AppliedTier` 大于 1。
- 其余情况这一行为空，节点隐藏，弹窗和现在一模一样。
- 显隐规则【实现裁定】：联动行跟随官方名字的显隐，不单独判定鼠标是否悬停。节点是 `Obj_Name` 的子节点，官方显示名字它就在，官方隐藏名字它就没。官方对防御设备只在悬停时显示名字，损毁瞬间那一下会短暂显示名字，这一下由"未销毁"条件挡掉。单独判定悬停要再加两处挂点并自己同步显隐，反而引入不稳定，不做。

```
      联动 3 台 · 伤害 150%      ← 新增行
           磁暴线圈             ← 官方名字
        ▓▓▓▓▓▓▓▓░░░ 180        ← 官方耐久条
```

### 5.4 刷新

- 即时：`FurnitureHeadBar.ShowHp` 后缀，第三个参数（`showName`）为真时当帧登记并写入。首帧就正确，没有"先出弹窗再蹦出一行"。
- 持续：`FurnitureHeadBar.OnLogicUpdate` 后缀，只处理登记表里的头条，未登记的直接返回。登记的头条在名字块可见期间每 0.2 秒最多重取一次内容，只读缓存的档位。档位变化后 0.2 秒内行内容更新。
- 内容由空变非空时建节点，由非空变空时隐藏节点。
- 只在文本变化时写。
- 退化行为：`ShowHp` 后缀没挂上时头条不会登记，联动行不出现；`OnLogicUpdate` 后缀没挂上时行在悬停开始那帧正确，但悬停期间不会中途更新。两种退化都不闪。

从头条反查家具：`showInstanceId` → `AgentModelManager.GetAgentModel` → `logicInstanceId` → `AgentManager.GetAgent` → `Furniture`。任何一步失败则清空该行。

### 5.5 稳定性对照

| 官方行为 | 对我方节点的影响 |
|---|---|
| 重写名字（`SetName`、`SetDisplayName`、`SetCustomName`） | 无，官方只写 `Text_Name` |
| 悬停进出、掉血降档、切楼层、过场隐藏 | 节点是 `Obj_Name` 子节点，自动同步 |
| 紧凑样式的透明度与缩放 | 继承，观感一致 |
| 头条销毁、模型重建 | 节点随之销毁，新头条首次显示内容时重建 |
| 官方标签行（也挂在 `Obj_Name` 下） | 各自独立节点，一上一下 |

不存在"事后重推"，也就不存在事件顺序问题。

## 6. 代码结构【实现裁定】

| 文件 | 职责 | 预估行数 |
|---|---|---|
| `CoilLinkMath.cs`（新） | 纯数值：档位、倍率、含 buff 的攻击力、联动行文案 | < 80 |
| `CoilLink.cs`（新） | 运行时：巡检、档位状态、写行、调官方 `OnInit`、漂移核对、trace | < 220 |
| `DeviceHoverContent.cs`（新） | 内容来源注册表 | < 100 |
| `DeviceHeadBarExt.cs`（新） | 两处 Harmony 后缀，节点的创建、更新、清理 | < 300 |
| `TeslaCoil.cs`（改） | 基础攻击提成常量 | +约 2 |
| `EndlessGuardPlugin.cs`（改） | cfg 绑定，`GuardTicker` 加一步 `CoilLink.OnStep()`，注册联动内容来源 | +约 6 |

- `DeviceXpRuntime.cs` 不改。伤害部分零新增挂点。
- `SurvivalLog.EndlessGuard.csproj` 需补三个 interop 引用：`UnityEngine.UI`（`Text`、`Graphic`）、`UnityEngine.UIModule`（`CanvasGroup`）、`UnityEngine.TextRenderingModule`（`Font`、`TextAnchor`）。现在工程只引了 Core、AssetBundle、Physics、AI 四个模块。
- `CoilLinkMath.cs` 链入单测工程，新增 `CoilLinkMathTests.cs`。
- 挂点签名按本仓约定用 `AccessTools.Method` 钉死参数类型。
- 各 Harmony 补丁类沿用现有逐类隔离挂载，单个补丁失败不影响其余。

## 7. 配置与文档

- cfg：`Defense.CoilLinkEnabled`，默认 true。
- `DESIGN.md`：新增功能小节；代码结构表、cfg 表、挂点清单各加相应条目；迭代清单加一条。
- `README.md`、`CHANGELOG.md`：按现有格式补条目。CHANGELOG 新条目放进已有的"未定号"小节，不等版本号。
- `suite/tools/gamekb/moddeps.json`：EndlessGuard 的 harmony 列表加 `FurnitureHeadBar.ShowHp`（4 参）和 `OnLogicUpdate`（1 参）；apis 加备注"`CoilLink` 在档位变化时改写线圈配置行 Attack 并调官方 `TowerDeviceComponent.OnInit` 重快照；`Zombie.TakeHpDamage` 保持只读"。该文件在单独的 suite 仓，登记时只动这一个文件。
- 版本号由作者定。

## 8. 验证

单测，只跑新增：

- N 为 0 或 1 时无 buff。
- 2 到 5 台的档位表。
- 6 台、7 台封顶。
- 24 → 29 / 36 / 48 / 72。
- 基础攻击为 0 或负数时不变。
- 联动行文案。

实机部分由作者执行，这是本仓硬规则 10：先实机再报"修好"。实现方交付构建、单测结果、trace 自证行和下面这份清单，不自行报"修好"。布局常量先按本文默认值，第 1 步的截图出来后再调。

1. 布局取证：悬停一台线圈，打一条布局 trace（名字与 `Obj_Name` 的 rect、锚点、字号、BestFit 开关与上下限、对齐），截图。据此微调位置和字号。
2. 1 台：无联动行，单发伤害 24。
3. 依次放到 2、3、4、5 台：每放一台，2 秒内出现一条写入 trace，悬停行跟着变，单发伤害为 29 / 36 / 48 / 72。有天赋时按官方公式。以 trace 行和僵尸血条为准。
4. 从 5 台拆到 1 台：同样 2 秒内降档；1 台时行消失，伤害回 24。
5. 稳定性：台数保持不变时连续观察一分钟，trace 里没有任何 `link` 写入行。反复悬停进出 20 次，悬停期间让线圈挨打、降档、切楼层、进出过场，联动行不闪、不残留，官方名字和耐久条始终正确。
6. 读档：台数不变的情况下重新进档，2 秒内恢复档位；再观察一分钟无重复写入。
7. 开关：`CoilLinkEnabled=false` 后 2 秒内还原，无联动行，伤害回 24。
8. 回归：电锯、箭塔、沙包悬停正常且无联动行；燃烧瓶、尖刺反伤伤害不变。
9. 卸载：删 dll 读档无异常。本功能零存档写入。

## 9. 风险与未知

- 头条 prefab 在加密资源里，布局只能实机量。影响仅观感。
- 紧凑样式 0.5 透明度下金色文字的可读性需要截图确认。判定规则：截图看不清，就给联动行单独加 `CanvasGroup` 并开 `ignoreParentGroups`，使其不随名字变暗。一行改动。
- 设备贴着屏幕上沿时，联动行可能出屏，因为官方的边缘吸附按官方节点尺寸计算。可接受。
- 克隆节点带有官方名字文本的全部组件。若官方有按子节点名或按类型遍历 `Obj_Name` 子节点的逻辑，理论上可能受影响。节点名用独立前缀，实机第 5、8 步覆盖。
- 游戏更新改了 `ShowHp`、`OnLogicUpdate`、`OnInit` 的签名：对应补丁或调用失败并写 trace，表现为联动行不出现或 buff 不生效，不会错乱。

## 10. 留给实现者

- 节点登记表的键与清理时机。
- 是否复用 `ArrowTower.HealModellessDevices` 每 2 秒已有的那次枚举，还是自带一个。
- 节点宽度常量、trace 文案、单测命名。
- 文件若超出预估行数，按职责再拆。
