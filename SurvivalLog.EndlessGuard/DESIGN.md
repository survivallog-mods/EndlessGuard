# 无尽守卫 EndlessGuard — 设计文档

> 本文档随源码存放在 mod 自己的文件夹内；**每次迭代改动必须同步更新本文档**（文档维护规则见 `docs\00-目录说明.md`）。
> 版本：跟随套件 version.json（发版号由作者定，本 mod 不自定版本）。
> 实证基线：gamekb `2026-10-23_26157732`（游戏 buildid 26157732 / RuntimeAssets 1.1.19611）；反汇编地址为该版 RVA。
> 定稿历程：2026-10-24 作者多轮拍板（数值三轮、内容层两轮、数量层四轮终定"采用官方探索物资难度方案"）。

## 1. 功能定位

无尽模式的"沦陷"系统对长期档是灭顶之灾：交易点、野外探险地图按阶段表逐个沦陷，全交易点沦陷后无人机交易入口直接收起，野外产出断绝。本 mod 四件事：

1. **永不沦陷**（PreventNewFalls）：拦掉唯一沦陷执行点，三模式（纯无尽/剧情无尽/休闲）通吃；
2. **旧档恢复**（RestoreFallenPoints）：已沦陷的交易点/探险图一次清账复活（营地除外）；
3. **倒计时清场**（StripPendingFallTags）：剥掉缓刑 tag，地图上的沦陷倒计时不再挂着；
4. **生存规划扩展**（ExtendScavengePlans）：注入 11 条拾遗系列新条目（超市拾遗·六~十 / 医院踏勘·三~五 / 学校摸排·三~五），D100-D300 每 20 天一条——**内容层**扩池解锁新物品（物资份数完全按官方"探索物资"难度，2026-10-25 作者定案撤数量层），给无尽后期持续供给 + 生存点回收（全买 494 点）。
5. **设备经验升级**（DeviceXp*，spec `docs/superpowers/specs/2026-10-30-defense-upgrade-arrowtower-design.md`）：五件防御设备（沙包 36001/尖刺 36002/电网 36003/电锯 36004/箭塔 99005）打怪承伤攒经验逐级成长，悬停可见等级进度（§2.7）；
6. **新防御设备：箭塔**（ArrowTower*，同 spec §4）：ID 99005 四表内存注入的高攻速射单体玻璃塔 + 程序化木塔模型 + 索敌动画与追踪箭矢（§2.8）。
7. **磁暴线圈联动增伤**（CoilLink*，spec `docs/superpowers/specs/2026-11-29-coil-link-damage-design.md`）：在场磁暴线圈按台数分档提高全部线圈伤害（2 台 120% … 5 台 300%，封顶 5 台，不看距离），改配置行 + 官方 `OnInit` 重读生效、零组件直写；悬停弹窗新增一行联动提示（自有节点，不走名字通道）（§2.9）。
8. **新防御设备：光棱塔 + 接力支援网 + 扩散**（PrismTower* / PrismForward* / PrismFx*，spec `docs/superpowers/specs/2026-12-01-prism-tower-design.md`）：ID 99007 单体直线光束塔（单塔射程 6、间隔 1.8 s）；5 格内的其他光棱塔接力支援开火塔（每发实时选网，最多 8 座），每座支援塔让这一发伤害 +150%、射程 +0.75 格（满配 12）、攻击间隔 −5%，支援塔支援一次扣半份电费并重新走攻击间隔（一座塔一个计时器）；支援 ≥2 座时命中点 2 格内扩散 30%+5%×支援数；光束随支援数增粗、接力支援光束、贴地冲击光波、散射光束（§2.10）。

配合逻辑：功能 1-3 保供给线（有图可去），功能 4 保产出线（去了有货、越买越富、点数有处花），功能 5-6 保防线（守得住、守得久——后期尸潮强度下防御设备从"一次性消耗品"变成长线养成）。

## 2. 实现原理（反汇编实证）

### 2.1 沦陷机制全链（2026-10-24 定案）

```
读档 Initialize(0x2653EE0) ┐
每天 OnDayChanged(0x26586F0) ├→ RecomputeTier(0x265BB80) ─→ ApplyFallenMapPoints(0x2649140)
休闲模式 OnCasualDayChanged(0x26578C0) ┘                            │
                                                     ┌─────────────┴─────────────┐
                                              调用点1 表驱动路径          调用点2 探险defer路径
                                                     └────────→ FallMapPoint(0x264CD90)
```

- **FallMapPoint 是全游戏唯一沦陷执行点**：全段 E8/E9 扫描实证仅 `ApplyFallenMapPoints` 一个调用方（两个调用点都在其中）。防守失败/援助失败**不直接沦陷**——防守、营地援助、道具只提供"缓刑"（`TryConsumeReprieve` 0x26644D0 / `TryConsumeExploreDefer` 0x26642F0 在 ApplyFallenMapPoints 内部决定跳过还是执行），到期无缓刑才在日 tick 沦陷。
- **点名表驱动**：`Config_EndlessTier`（每阶段一行）三张列表 `FallMapPoints` / `StoryFallMapPoints` / `DroneFallMapPoints`（纯无尽/剧情无尽/无人机交易三套 List\<int\>）+ 探险地图的 DeferredFallTag（`TagManager` tag，由 `DeferredFallTag(pointId, tier)` 0x264C030 生成）。
- **FallMapPoint 内部落档动作**（反汇编调用序列实证）：
  `GameCounter.SetCounter("endless.fall_tier_<点ID>", tier)`（counter key 字面量 0x5BCC560）+ 取消该点援助请求（CancelAidRequestsOfFallenPoint 0x264AAE0）+ 营地特殊结算 + 公告文本生成（未解锁过的点静默沦陷）+ `GameSaveData.FallenMapPointIds` 加名单（List.Add 内联）。
- **封锁判定权威源 = `GameSaveData.FallenMapPointIds`**（`List<Int32>`，**字段偏移 0xE0**，getter 0x11B4A20 是裸 `mov rax,[rcx+0E0h]` 故 E8 扫描零命中）：`IsCampFallen`(0x2654390) 尾跳 `List.Contains` 实锤；UI 侧 `TradeMapStatusTools.Build`(0x27FE650) 同样读 0xE0 字段 + `GetFallDisplayDay`(0x26519F0，读 counter 仅展示"已沦陷第N天") + `HasTag`。**没有第四份暗账。**
- **全交易点沦陷封印**：`TrySealTradeAccess`(0x2665FC0) 遍历 Config_MapPoint 交易类点对名单 Contains，全灭则 `TagManager.AddTags("EndlessAllTradePointsFallen")`（字面量 0x5B80818），无人机交易入口据此收起。
- 游戏原版**无解沦陷路径**：TradePointStatus 的"解围 relieved"（`endless.relieved_sec_`）只是近期救援成功的 UI 展示态，不是恢复机制。

### 2.2 功能 1：永不沦陷

Harmony prefix 拦 `EndlessManager.FallMapPoint`（私有方法，签名 `(GameSaveData, TagManager, int, int, ref string, bool, bool)` 全非泛型，interop 兼容）恒 `return false`。上游反汇编实证 `test al,al; je` 跳过分支 = "未新沦陷"语义：无横幅、无遗产事件、无封锁写入、TrySealTradeAccess 永不触发。日 tick 每天只跑一次，无重试循环风险。

### 2.3 功能 2：旧档恢复（跑在补账后）

Harmony postfix 挂 `EndlessManager.Initialize(saveData, gameMode)`（读档补账 ApplyFallenMapPoints 之后执行，时序安全；功能 1 关闭时补账可能先沦几个点，恢复例程随后照样清掉——幂等）。非无尽模式空跑。四步全走原版 API：

1. 遍历 `FallenMapPointIds` 副本，`EndlessManager.IsCampMapPoint(id) == false` 的点从名单移除（**营地排除**，见 §6 红线）；
2. 每个恢复点 `GameCounter.SetCounter("endless.fall_tier_" + id, 0)`（GameCounter 无删除 API，清零即可——该 counter 只供展示，功能判定不走它）；
3. 若恢复了交易类点 → `TagManager.RemoveTags(["EndlessAllTradePointsFallen"])`（无人机入口封印解除）；
4. （并入功能 3）剥恢复点的 deferred fall tag。

全程 try/catch + trace 自证文件（恢复点清单/清了什么），半途异常只留不一致展示、下次读档幂等跑齐。

### 2.4 功能 3：倒计时清场

`TagManager.GetTagKeys()` 枚举 → 按 `TAG_DEFERRED_FALL_PREFIX` 前缀过滤 → `RemoveTags`。前缀**不硬编码**：运行时 interop 直读 `EndlessManager` 私有静态字段 `TAG_DEFERRED_FALL_PREFIX`（私有字段可读，RoleUnlock/PowerProbe 同款路数），读不到则降级跳过。UI 侧 `TradeMapStatusTools.Build` 每次开图重建（`BattleLogicWorld.OnRequestOpenMapFromUI` 0x305D6B0 / `AE_OpenMap.Run` 0x30A4590 实证），清理后重开地图即生效。

### 2.5 功能 4：生存规划扩展（洞察/发现等级系统实证 + 三层方案定稿）

#### 2.5.1 官方机制（2026-10-24 二次考古定案，全部反汇编实证）

- **洞察卡体系**：拾遗/踏勘/摸排系列 = `ExploreDiscoveryTools` 的"洞察卡"。`GetDiscoveryLv(图)`（0x2825E80）= 遍历该图卡注册表 `_cardsByMap[图]` 逐张 `HasActivated` 计数 → **发现等级 = 已购卡数**。
- **物品门槛**：物品池（Config_RandomGroup）每件物品带 `DiscoverLvList` 门槛，抽取时仅 门槛≤等级 的物品参与（`GetDiscoverThreshold` 0x2825E00；地面 `GroundLootManager.SpawnOneAnchor` 0x26EA440 / 柜子 `FurnitureLootTools.FillRandomLoot` 0x283D600 双通道都吃 discoverLv）。**卡的效果 = 解锁池中被封印物品（品质型），不是数量加成。**
- **注册表**：`EnsureRegistry`(0x2825710) 从 GameSetting 键 `ExploreInsight_Maps` / `ExploreInsight_Cards_<图>` / `ExploreInsight_LvGate_<图>` / `ExploreInsight_Ramp_<图>` 加载，默认值 ccctor 硬编码，`_registryLoaded` 一次性加载。**新 talent ID 不进注册表就没有任何效果。**
- **追加波（买卡立刻见效的官方机制）**：`FurnitureLootManager.RefreshForCurrentMap`(0x26D2DC0) 进图时对比 counter 快照 `furnitureloot.discoverlv.<图>` 与当前等级，落后则**逐级调 `AppendDiscoveryWave`(0x26D1BB0)**：全图每个可搜柜子 FillRandomLoot(count=该柜 LootRandomCount, **guaranteeLv=新等级**)——保底必出新解锁档物品。即"买卡 → 下次进图 → 全图柜子集体上一波含新货"。
- **探索物资难度（数量层官方旋钮，v5 采用）**：建档六维难度之一 `DifficultyParamType.ExploreLoot=6`，四档（Config_DifficultyParam 实数）：丰富=1.3（每件 30% 概率翻倍）/ 标准=1.0 / 稀少=0.75（25% 不出现）/ 极少=0.5（50% 不出现）。生效点 `DifficultyTools.RollExploreLootCopies`(0x31BC080) **生成时逐件摇份数，地面与柜子双通道都已接**。预设档：满仓无忧=全丰富、弹尽粮绝=稀少、尸海围城=标准。
- **刷新背景参数**（三图，Config_MapPoint 实数）：残破超市(1004) 19 锚点/轮激活 6-12/地面+家具间隔均 5 天；废弃医院(1005) 45 锚点/14-28/地面 5 天+**家具 0**；废弃学校(1002) 57 锚点/18-36/地面 5 天+**家具 0**。柜子每次填几种 = `Config_Furniture.LootRandomCount`（偏移 0x13C；池 0x128、角色变体池 P1-P4=0x12C-0x138）。地面每锚点每轮仅 1 种（`GetUniqueRandomItems(池,1)` 实锤）。

#### 2.5.2 数值总表（11 条目，2026-10-24 作者三轮拍板定稿）

全局每 20 天一条，D100 → D300；消耗超市 +8/档、医院学校 +12/档：

| 条目 | Talent ID | 条件集 ID | 解锁日（SurvivalToDay） | 前置（TalentNeed） | 消耗（LvUpCost） |
|---|---|---|---|---|---|
| 超市拾遗·六 | 31606 | 48201 | 100 | 31605（拾遗·五） | 30 |
| 医院踏勘·三 | 31623 | 48202 | 120 | 31622（踏勘·二） | 32 |
| 学校摸排·三 | 31633 | 48203 | 140 | 31632（摸排·二） | 32 |
| 超市拾遗·七 | 31607 | 48204 | 160 | 31606 | 38 |
| 医院踏勘·四 | 31624 | 48205 | 180 | 31623 | 44 |
| 学校摸排·四 | 31634 | 48206 | 200 | 31633 | 44 |
| 超市拾遗·八 | 31608 | 48207 | 220 | 31607 | 46 |
| 医院踏勘·五 | 31625 | 48208 | 240 | 31624 | 56 |
| 学校摸排·五 | 31635 | 48209 | 260 | 31634 | 56 |
| 超市拾遗·九 | 31609 | 48210 | 280 | 31608 | 54 |
| 超市拾遗·十 | 31610 | 48211 | 300 | 31609 | 62 |

- ID 分配实证：Talent 新 ID 全空闲；条件集镜像段 31633-31635 被 Config_ConditionSet 火锅条件占用，故走独立段 **48201-48211**（全表最大 48151，天然无冲突）。
- 官方曲线对照：超市 31601-05 消耗 10/12/14/16/18（+2/档）解锁=Supermarket_Open+PlanLvGate 链；医院 31621/22、学校 31631/32 消耗 12/16（+4/档）。新条目定位 D100+ 后期档（官方池 LvUpCost 上限 480）。全买合计 **494 生存点**。

#### 2.5.3 内容层：篮子 + 降档（每张卡 = 新物品一批 + 官方封印货压轴）

原则：**降档 = 只把官方埋在池中但门槛高于现有卡数的内容降到可解锁级**（保持相对顺序，不发明门槛语义）；**篮子 = 从全 3875 件物品表精选、与该图现有池去重后的 mod 自配内容**（同名物品以显式 itemId 定位，离线校验脚本程序化核对）。2026-10-24 实现期数据裁决：超市·六篮子 纯牛奶/车达芝士片（已在超市池 Lv0）替换为 面包/意面；超市·七 咖啡（同名双 ID）定为 现磨咖啡(itemId=7, ×1)。

| 卡 | 等级 | 篮子（扩池新增） | 压轴（降档/原生） |
|---|---|---|---|
| 超市·六 | Lv6 | 精制碘盐、白砂糖、黑胡椒粒、面包、意面、饼干、糖 | 万能加固件×2·纸箱（原Lv12降档） |
| 超市·七 | Lv7 | 德式大肉肠、速食味噌汤、现磨咖啡×1、草莓、西瓜 | 酿造酱油×2、陈醋×2（原生） |
| 超市·八 | Lv8 | 金枪鱼鱼段、小猫鱼、水果运输箱 | 开锁器（原Lv13降档） |
| 超市·九 | Lv9 | 半扇猪肋排、完整牛里脊、零食大礼包 | 乳清蛋白粉×2（原生）、撬棍·纸箱（原Lv14降档） |
| 超市·十 | Lv10 | 整只全羊、巨型火鸡、完整猪后腿（收官盛宴） | 万能加固件·货车（原生）、撬棍·货车（原Lv15降档） |
| 医院·三 | Lv3 | 维生素、康复新液、家庭急救手册 | 幸存者的应急药品（原Lv6降档） |
| 医院·四 | Lv4 | 治疗药、强效消毒喷雾、叮当罐子、荧光棒 | 开锁器（原生Lv4） |
| 医院·五 | Lv5 | 吗啡注射液、整箱功能饮料、高浓度消毒喷雾、照明弹 | 兴奋剂（原Lv7降档） |
| 学校·三 | Lv3 | 草莓、西瓜、卷烟 | 巧克力棒×2、无盐黄油×2（原生） |
| 学校·四 | Lv4 | 白玉菇种子、甜菜种子、韭菜种子 | 金枪鱼罐头（原生Lv4）、松茸种子（原Lv6降档） |
| 学校·五 | Lv5 | 松茸、灵芝（本体） | 乳清蛋白粉×2、冻奥尔良烤翅、撬棍·实验室（原生）+ 灵芝种子、冷冻整只火鸡（原Lv8降档） |

- 每级都有实解锁（无空档）；份数：日常类 ×2、大件肉 ×1，落表逐件定。
- 仍封印留白（明示）：学校尖叫鸡（原Lv7）、学校医务室应急药品（原Lv9，医院侧同款 Lv3 已可出）。

#### 2.5.4 数量层：已撤除（2026-10-25 作者定案）

> 作者定案："RichnessStep 按官方的默认难度来就行……这俩配置不要，放出来别人也看不懂。"

- **物资份数完全按存档"探索物资"难度档**（丰富 1.3/标准 1.0/稀少 0.75/极少 0.5），mod 不做任何叠加——原 `RollExploreLootCopies` postfix 与 `RichnessStep` 配置已删除，官方函数零接触。
- 拾遗卡只保留**品质层**效果：解锁池中被封印物品（篮子+降档，§2.5.3）。
- **历史否决项**（设计过程否决，勿复活）：私有"锚点+2/级、每点抽取+1/2级、刷新周期 5→2 天、每柜 LootRandomCount 加成"曲线；以及 v5 的"档位值+0.3×卡数"叠加公式（2026-10-25 一并撤除）。

#### 2.5.5 注入与生效实现

1. **表注入**（RoleUnlock 同款内存表，零存档写入）：`cm._Config_Talent_Dict` +11 行（字段照抄兄弟行：Type=2/Lv=1/Available=1/DemoTwoMode=0/EndlessMode=0/IsReget=false/Icon+WebIcon 同系列/Name_Local+Dec_Local 直写中文）+ `cm._Config_ConditionSet_Dict` +11 行（Source=`PlanLvGate_<TalentID>`、TalentNeed=[前置]、SurvivalToDay=解锁日）。
2. **注册表追加（效果生效的关键）**：mod 启动时在 `EnsureRegistry` 首次调用前把新 ID 追加进 GameSetting `ExploreInsight_Cards_<图>`（1004→31606-31610、1005→31623-31625、1002→31633-31635）；若时机不可控 → interop 置 `_registryLoaded=false` + 清 `_cardsByMap`/`_mapByCard` 强制重载；终极兜底 = postfix `GetDiscoveryLv` 返回值 += 新卡已购数。
3. **内容落表**：篮子 = 往对应池 `IdList/CountList/DiscoverLvList` 追加条目（挂各自等级门槛）；降档 = 改既有槽位门槛值。
4. **购买走官方链**：PlanPick 已证 `OnBuySurvivalPlan`(0x2833A30) 不查候选名单，扣点/激活/存档全原生；买卡后官方追加波（§2.5.1）下次进图自动上货。
5. **不进官方随机池**（RandomGroup GroupType=2 一律不加）：官方卡面走 ConstantText 本地化键查表会显示键名；新条目**只经 PlanPick 自选界面上架**。

### 2.6 存档安全性论证（功能 2 的红线级论证，2026-10-24 作者质询定案）

- **格式层零风险**：功能 2/3/4 从头到尾不碰存档文件，只改内存对象（名单/counter/tags/配置表/难度倍率），落盘由游戏自己的序列化在正常时机完成。写入 API 全是原版自用（`TagManager.RemoveTags` 0x27FD5B0 原版 76 处调用；`GameCounter.SetCounter` 即沦陷写档同款；名单是 GameSaveData 原生字段）。
- **清完状态 = 原版天然状态**：全新无尽档就是"空名单+无计数+无沦陷 tag"。
- **营地红线（2026-10-25 细化）**：仅已进入撤离剧情链的营地（campState=Evacuated/Lost）不恢复；普通日程沦陷的营地照常恢复（全量诊断实锤 1100/1101 两营地 campState=0，撤离链未跑、无剧情冲突——原一刀切误伤即作者验收"两个沦陷点不恢复"的根因）。
- 兜底：存档目录 .snap0-5 + .bak 轮转；全程 trace 自证；装机验证 = 复制存档目录当测试档先跑。

### 2.7 功能 5：设备经验升级（2026-10-30 实现，Task 1-5/9）

机制四层，全部实证见 `docs/superpowers/specs/2026-10-30-defense-upgrade-arrowtower-design.md`（mdump interop 实测 + gamekb dump，地址与签名钉死在各类头注释）：

1. **纯数值内核**（DeviceXpMath.cs，零游戏依赖、单测 101/101）：等级曲线=累计阈值 `{1200,3600,8400,16800}`（"阈值即到达"，一波普通尸潮升不满）；成长复利一律 `Math.Pow`、取整一律 `AwayFromZero`。成长步长/等级上限 Task 9 全部参数化（可选参数默认值=spec §3.5 定值），cfg 直传：武器类攻 `×(1+WeaponAtkStep)^lv`（默认 0.15）、间隔 `×(1−WeaponIntervalStep)^lv`（默认 0.08，下限 0.6×base 不入 cfg）、耐久 `+base×HpStepRatio`（武器 0.30/沙包 0.25/箭塔 0.15 定值）、受伤 `×DefFactor^lv`（武器 0.90/沙包 0.88；箭塔恒 1=无减伤成长）、箭塔射程 `+0.55 格/级`（Lv1 3.0→Lv5 5.2）。
2. **四锚点 Harmony**（DeviceXpRuntime.cs，逐类自动装配、全 try/catch + trace）：① `FurnitureDurabilityComponent.TakeDamage(int,bool,string,bool)` prefix 缩伤害（ref 写回截断取整；isRepair 不缩）+ postfix 按实掉血入账（沙包 ×2）；② `TowerCombatManager.FireDevice(Furniture, TowerDeviceComponent, IReadOnlyList<long>)` 前缀快照目标 HP、后缀按 `attack×count` 入账 + 快照存活→现在 ≤0 者逐个击杀追加（50%；HP 两次读数均有效才计，防幻影击杀），并 raise 托管侧 `DeviceFired(long,Vector3,long)` 事件（T8 弹道/动画消费）；③ `ApplyZombieBite(Zombie)` 反伤入账（尖刺 CounterDamage）；④ `HitZombieByWreck` 残骸撞尸入账。列表强转兜底链（List→IReadOnlyCollection→告警不记账）消除武器经验静默归零。
3. **账本 + 巡检对账**（DeviceXpStore.cs + OnStep）：设备键=`(存档槽 GetLastPlayFileName, 家具配置 id, 格子坐标 "x,z")`（不可达退化实例 id）；条目 `{xp,lv}`，原子写（tmp+rename）+损坏容错，路径 `BepInEx/plugins/EndlessGuard_data/device_levels.json`——**mod 本地 JSON，零游戏存档写入**，删 dll 读档即还原官方数值。入账只置脏，GuardTicker 每 2s 统一落盘；巡检同时做读档重放：逐台比对 live 组件值与"账本等级+首见基线"的目标值，漂移才 ApplyLevel 重放（幂等收敛），**cfg 步长改动同经此通道 2 秒内自动重算已升级设备**。校准熔断器（RecalFuse）：连续 3 步不收敛即停（封死官方钳制 MaxDurability 时的每 2s 回血循环），槽切换复位。
4. **升级生效与展示**：ApplyLevel 直写 `TowerDeviceComponent.Attack/AttackIntervalSeconds`（+箭塔 `AttackRangeSqr`=TargetRange²）与 `FurnitureDurabilityComponent.AddMaxDurability/AddCurrentDurability`（正增量回满=升级满血语义）；基线"首见即拍"先于任何改写。悬停（DeviceXpHover）postfix 挂 `Furniture.PushTowerDeviceHoverName(bool)`（反汇编逐指令实证显示名通道=NotifyInstance 0x45A→AgentModel.Furniture_SetDisplayName，可写），**不再经该通道重推**「名称 Lv.N · 升级 x/y」（满级 MAX）——旧"补推 1114"已退役：2026-10-31 退役时记为"通道对增写已死、增强文本从未出现"（记录在 `DeviceXpHover.cs` 类头，该文件按 spec 非目标未改），2026-11-29 复核推翻该判断：通道可写，作者观察到的症状是"有时生效有时不生效、与官方名来回切换"。成因：每次隐藏悬停条（`Furniture_HideHeadBar` → `HideHp`）都按配置行名字重置 `_baseName`（`SetName`/`SetDisplayName`/`SetCustomName` 三个写入方同此），补推的名字被冲掉，根因见 §2.9；该后缀现在只作悬停事件触发器打 trace（`[XP] hoverinfo`），等级文本改由派生配置行的名字本身承载。悬停弹窗扩展的现行设计（自有节点）见 §2.9。

**cfg 门（Task 9）**：`Defense.XPEnabled=false` → `XpOn()` 门让全部 XP 补丁早退（无入账/无减伤写回/无对账/悬停官方原名），账本冻结不改写；已生效属性本局保留，重启读档还原官方原厂值。箭塔 FX 喂养（NoteTower）在 XP 关时照走——特效属塔本体，不设开关。其余旋钮（倍率/阈值缩放/等级上限/各类步长）读侧直取 `ConfigEntry.Value`：改值即刻生效，步长类经巡检 2 秒内重算；`MaxLevel` 只封顶今后升级（只升不降裁决，已超上限的账本等级属性保留，调回自动续上）。

### 2.8 功能 6：新防御设备「箭塔」（ID 99005，Task 6-8）

1. **四表内存注入**（ArrowTower.cs，ScavengePlans 同款巡检模式）：`Config_TowerDevice`（攻 14/间隔 1.5s/射程 3.0/单体 MaxHitTargets=1/可被 3 尸咬/HP 100=电锯一半/耗电 6/箭矢不减速）+ `Config_Furniture`（结构字段全量照抄 36004 电锯行，仅覆盖名称/ResName=P_Tripo05/HP/耗电）+ `Config_Item`（包裹，TargetFurnitureID=99005，UseAction 复用官方拆封动作 100026004）+ `Config_ProductionList`（配方=木片×2+铁皮+碎玻璃，defense_exp=25）。ID 取 **99xxx 预留段**（作者裁决：紧贴官方空位必撞号）。`Config_DefenseLv.Lv4.unlock_recipes [403]→[403,99005]`（与电锯同档）。行级幂等 upsert + 五 dict 哨兵复查（官方 Initialize 重建表后自动重放）；全列表字段非 null（官方消费方直读 .Count）。
2. **程序化模型**（ArrowTowerModel.cs，spec §4.3 v2 精致版）：约 60 图元/≈900 面内存拼装木质望塔（石基+挑台+垛口+四坡顶+旗），材质克隆已放置设备 URP 材质改色（三级降级链：克隆→Shader.Find→Sprites/Default）。**Spike 结论**（对 10-29 build 逐指令核读）：`BattleResource` 缓存是归还复用池（TryGetCache=弹出非查询），直接 StorePrefab 我方模板会被 AddCache 杀掉——故改为 **Harmony postfix 挂三个 `LoadGameObject` 重载**：path 含「P_Tripo05」且 `__result==null`（miss 返 null 不抛）时补发模板 Instantiate 并镜像命中路径后处理（`__result` ref 回写 + IsByRef 静态核验）；失败两态隔离（补丁漂移→官方兜底盒+告警，postfix 异常→原样放行）。锚点「Head」（旋转弩机）/「Flag」（旗）为根的直接子物体，供 T8。
3. **动画与弹道**（ArrowTowerFx.cs + ArrowTowerFxMath.cs，纯函数单测）：per-frame MonoBehaviour（双构造器 + public 生命周期，interop 桥接红线）；待机弩机 ±15° 正弦扫描、旗 ±16° 摆动；订阅 DeviceFired 索敌转向（120°/s 上限，待机/追踪共用 world→local yaw 换算）+ 0.2s 后坐；**追踪式箭矢=必命中表现层**（伤害在 FireDevice 内即时结算，箭只追目标实时位置，0.25s 上限/死亡飞最后已知点，并发 ≤8）。升级脉冲经 RenderPulse() 队列转投（Head 缩放 0.6s，emissive 不可靠裁决见类头⑥）。整组件不设开关（FX 属塔本体，装上即生效；总开关关时模型 Supply 拒供天然静默）。

### 2.9 功能 7：磁暴线圈联动增伤 + 悬停弹窗扩展（2026-11-29 实现，Task 1-4）

现行设计方案汇总（线圈与光棱塔对照）：`docs/superpowers/specs/2026-12-03-defense-towers-design.md`。

规则【作者决议】（spec §2）：在场磁暴线圈（99006）有几台就算几台——不看距离、楼层；封顶 5 台，全部线圈共用同一档位；只有 1 台时没有 buff，拆到只剩 1 台 buff 消失。"在场"判定【实现裁定】：当前世界里已安装且未销毁的线圈家具——断电、损坏待修、已落地未完工但还立着的照算（"存在就算"），未拆封的包裹（物品不是家具）与已销毁的不算（九步清单未覆盖这些状态，交付时另列三条显式检查）。档位数值写死在代码里（`CoilLinkMath.Multipliers`），不进 cfg：

| 在场台数 N | 1 | 2 | 3 | 4 | 5（及以上） |
|---|---|---|---|---|---|
| 伤害倍率 | ×1.0 | ×1.2 | ×1.5 | ×2.0 | ×3.0 |
| 相当于 | 100% | 120% | 150% | 200% | 300% |
| 线圈单发攻击（基础 `TeslaCoil.BaseAttack`=24） | 24 | 29 | 36 | 48 | 72 |

实证基线（spec §3）：反汇编 11-19 知识库版，并与实机 11-26 构建逐指令归一化比对，35 个相关方法全部一致；**本节地址为实机 11-26 构建 RVA**，非页首 10-23 基线。机制五层：

1. **纯数值内核**（CoilLinkMath.cs，零游戏依赖，单测 28/28）：台数→档位（夹到 1..5）→倍率 / 含 buff 攻击力；取整一律 `AwayFromZero`；基础攻击 ≤0 原样返回（不做乘法）。基础攻击单源=`TeslaCoil.BaseAttack`（原 `InjectTower` 里写死的 24 提成常量，`TeslaCoil` 与 `CoilLink` 同引）。天赋不受影响：官方公式"攻击力 × (1 + 天赋比例)"，buff 在攻击力里，天赋照常叠在最外层。
2. **状态式巡检：写行 + 官方重读**（CoilLink.cs）：逻辑状态只存一个数（另有只在病态下才写入的熔断表）**`AppliedTier`（当前已写入的档位，初值 1）**——buff 是否生效、生效到哪一档的唯一事实，伤害与悬停 buff 都读它。`GuardTicker` 每 2 秒调一次 `CoilLink.OnStep()`，排在 `TeslaCoil.OnStep` 之后（行注入必须先于档位写入），每步依次：
   - ① 就绪门：总开关关 / 世界未建（主菜单、读档半程）/ Agent 列表空 = 整步跳过，不改档位；② 枚举在场线圈（自带一份：`GetAllAgent()` 滤 `IsDead` → `TryCast<Furniture>` → 基础行=线圈 id；线圈不在经验名单，`DeviceXpRuntime.DevicesInPlay` 枚举不到它）；③ 目标档位 `TierOf(N)`（联动不设开关、常开），期望攻击力 `BoostedAttack(BaseAttack, 档位)`；④ 取线圈 `Config_TowerDevice` 行（拿不到=返回，不改档位）。就绪探测/枚举/取组件/总开关门四个助手是 `DeviceXpRuntime` 同款 private 成员的照抄副本（spec §6：该文件不改）。
   - **行漂移核对**：行的 `Attack` ≠ 期望 → 重写行。常态零写入；官方重建配置表后 `TeslaCoil.Inject` 把行拍回基础值时由它修回，已在线圈不受影响。
   - **组件漂移核对**：逐台 `TowerDeviceComponent.Attack` ≠ 期望 → 调官方 `TowerDeviceComponent.OnInit(99006)`（0x30CC820）重读。依据（spec §3.2）：组件攻击力（+0x44）**只有一个官方写入方 `OnInit`**——从配置行重快照全部数值，同时重掷间隔抖动、重读间隔天赋、把开火计时器（+0x7C）复位；方法内无事件注册，可重复调用（本仓升级路径 `DeviceXpRuntime.ReinitFromRow` 已在运行中调用）。开火 `TowerCombatManager.FireDevice`（0x290BE40）开头只读组件攻击力，全程不写。
   - **写入与还原不设单独路径**：档位一变，行先被行核对重写，随后全部在场线圈的组件值都与期望不符，组件核对自然让官方把每台重读一遍（等价于 spec §4.3"写行 → 逐台 OnInit → 记档位"）；之后新落地的线圈官方建组件时读到的行已含 buff，不用管。
   - **trace**：档位变了打 `[Coil] link N=<台数> tier=<档位> ×<倍率> atk <旧>→<新> reinit=<本次重读台数>` 并记 `AppliedTier`；档位没变但本轮有写入打 `[Coil] link fix N=<台数> atk <行旧值>→<期望> reinit=<本次重读台数>`。稳态（台数不变）零写入、零 trace；写入只发生在档位变化（放、拆、损毁线圈，切换开关，进档后台数与已记档位不同）或漂移修复时。
   - **收敛熔断**（`_unconverged`：线圈 InstanceId → 当时的期望值）：官方 `OnInit` 之后组件攻击力仍 ≠ 期望的线圈（只有游戏更新破坏了「OnInit=行值」才会出现）记入表，同一期望值下不再对它重读、只留一条 trace——否则每 2 秒全部重读、开火计时器被反复复位（间隔 2.2 秒 > 巡检 2 秒 = 线圈几乎不开火）；期望值变化（档位变）自动重试，表超 256 条清空。
3. **为什么稳 / 代价**（spec §4.6/§4.7）：组件值的写入方仍然只有官方 `OnInit`，mod 只写配置行（行是进程内存态）；没有每发动作、没有"改了再改回去"，不存在两个写入方抢同一个值；官方任何时候重建组件（读档、修理、重进）读到的行都已是含 buff 的值。零存档写入：`AgentConfigId` 不变，组件攻击力不进存档（塔设备存档数据只存开火计时器 `TowerAttackTimerSeconds`），拆 mod 无痕。代价：识别延迟最长 2 秒（最多一发按旧档位结算）；档位变化那一刻全部线圈的开火计时器被官方 `OnInit` 复位一次，各最多延后一发；面板/图鉴里读这一行攻击力的数字随档位变化（=当前实际值）。备选（未选，spec §4.8）：直接写各线圈组件攻击力 + 挂 `OnInit` 后缀补贴——mod 成为组件值的第二个写入方，违背 fixwave2 原则，还要自己维护"哪些线圈被改过"。
4. **不碰的东西**：官方伤害公式与扣血逻辑零接触——`Zombie.TakeHpDamage`（0x318DA60）是公共扣血入口（燃烧瓶、尖刺反伤、残骸撞击都走它），不挂不改，现有 `ZombieTakeHpDamagePatch` 保持只读；`DeviceXpRuntime.cs` / `DeviceXpHover.cs` 未改，伤害部分零新增挂点；连发数、攻击间隔、射程、目标数、耗电的配置值都不变；线圈不在经验名单，本功能不受 `Defense.XPEnabled` 影响。
5. **悬停弹窗扩展：自有节点**（DeviceHoverContent.cs + DeviceHeadBarExt.cs）：
   - **根因**（旧"补推 1114"退役，纠正 §2.7 第 4 点旧表述）：悬停弹窗是 uGUI 头条 `FurnitureHeadBar`（不是 WebUI）。悬停 = `Furniture.OnShowName`（0x3153BC0）→ 通知 1019 → `FurnitureHeadBar.ShowHp(hp, max, showName: true)`（0x3040070）→ `Obj_Name` 激活；离开 = 通知 1013 → `Furniture_HideHeadBar`（0x2FBC140）→ `HideHp` → `Obj_Name` 失活并**用配置行名字重置名字**。名字存储 `_baseName` 的三个写入方（`SetName`/`SetDisplayName`/`SetCustomName`）都从配置行名字或玩家自定义名重新推导——旧方案"官方推完再补推"每次隐藏都被这个重置冲掉，下次显示又是官方名，这就是作者看到的"有时生效有时不生效、与官方名来回切换"的根因；且普通悬停不触发通知 1114，只有掉血、损坏路径才推送，所以补推只在挨打后恰好生效；它推翻了 2026-10-31 记录里"通道对增写已死"的判断。
   - **现行做法**：不在名字通道里加字。`DeviceHeadBarExt` 在 `Obj_Name` 下挂一个**自有 buff 图标行**（名 `EG_HoverBuff`，独立前缀——官方若按名搜 `Obj_Name` 子节点不会误中）：行下每个 buff 一格「图标 + `Lv.N`」，按登记顺序横向排；行水平居中于名字块，垂直取「名字文字底」与「耐久条顶」（血量填充图 `Img_HpValue` 实测换算到 `Obj_Name` 本地，量不到用默认间距 54；`Obj_Hp` 是罩住名字区的大容器、不能当血条量）的中点，即名字与耐久条之间。行/格子/图标是新建的 `RectTransform` 节点（图标 `Image`，Sprite 来自内嵌 PNG `Resources\eg_buff_coil_link.png`，`HoverIcons` 首次取用解码、全会话一份；解码必须走 `ImageConversion.LoadImage_Injected` 直调——本机 interop 里公开的 `LoadImage` 因 `ReadOnlySpan<T>.GetPinnableReference` 签名不一致而 JIT 失败，详见 `HoverIcons` 类头）；等级文本照官方先例 `NewTagRowText`（0x303B450）克隆 `Text_Name.gameObject` 后改属性（继承字体/材质/阴影/层；关 BestFit、字号 20、横纵溢出均 Overflow、左中对齐、金色 `#FFC94D`、`raycastTarget=false`）。行上挂 `CanvasGroup` 且 `ignoreParentGroups=true`——不随名字块的 0.5 透明度变暗（小图标半透明看不清），缩放仍继承（0.7：图标 28 → 屏上约 20px）。只写自有节点，`Text_Name` 与官方节点只读。**节点是 `Obj_Name` 的子节点，官方代码不认识它、从不改写：官方显示名字它就在、隐藏名字它就没**——显隐自动同步，不存在"事后重推"，也就不存在事件顺序问题。
   - **内容来源注册表** `DeviceHoverContent`：往弹窗里加 buff 的唯一入口——`Register(Provider)`（输入家具，输出若干 `HoverBuff`{Id, 图标 Sprite, 等级}），`Build` 按登记顺序收集（图标为 null 的条目跳过并落 trace），单来源异常落 trace 后继续下一个；后期叠加的其他 buff 同样注册一个来源，自动排进图标行。受理对象 `IsCandidate` = 官方四件套 + 箭塔 + 线圈及其派生行；普通家具不登记、不建节点。首个来源 = `CoilLink.HoverBuffs`：只读 `AppliedTier`，悬停的是线圈、未销毁、`AppliedTier` > 1 才输出一条联动 buff（等级=`AppliedTier`，显示 `Lv.N`，N=联动台数、封顶 5），否则为空（行隐藏，弹窗和现在一模一样）。显隐【实现裁定】：buff 行跟随官方名字显隐，不单独判定鼠标是否悬停（单独判定要再加两处挂点并自己同步显隐，反而引入不稳定）；官方对防御设备只在悬停时显示名字，损毁瞬间那一下的短暂显示由"未销毁"条件挡掉。
   - **两处 Harmony postfix**（`AccessTools.Method` 钉死参数类型，逐类自动装配，各自 try/catch 落 trace、同文只打首条）：① `FurnitureHeadBar.ShowHp(Int32,Int32,Boolean,Int32)`（0x3040070）——第三参 `showName` 为真时当帧反查家具（`showInstanceId` → `AgentModelManager.GetAgentModel` → `logicInstanceId` → `AgentManager.GetAgent` → `Furniture`，任一步失败取空），受理设备才登记头条（登记表键=`bar.Pointer`）并立即写入，**首帧就正确**，没有"先出弹窗再蹦出一行"；② `FurnitureHeadBar.OnLogicUpdate(Single)`（0x303BD10）——每个头条每帧都会调到这里：未登记的一次字典查询即出；登记的头条在名字块可见期间每 0.2 秒至多重取一次内容（档位变化后 0.2 秒内 buff 等级更新）；登记表清扫至多每 2 秒一次（每 64 次调用才读一次时间），头条销毁则登记项移除（节点随头条销毁）。通用规则：内容签名（buff id:等级 以 `|` 相连）与上次相同且行仍在时不写（行被外部销毁则重建重写；写入失败的内容在变化前不重试，不每 0.2 秒重抛一次）；内容由空变非空时建行、由非空变空时隐藏行；格子按 buff 数增减（多出的隐藏不销毁、复用）；非空时**先激活行再写图标、等级文本与排布**（防克隆体自带组件的 OnEnable 回写）；头条被官方转给非受理家具时旧行当场隐藏。
   - **裁定与退化**：悬停 buff 行**不判总开关**——它是"已生效档位"的只读显示，总开关运行中关掉后 buff 本局仍在（全 mod 现有约定），隐藏行会误报实际状态；开局即关则档位恒 1、无 buff 可显。`ShowHp` 后缀没挂上 → 头条不登记、buff 行不出现；`OnLogicUpdate` 后缀没挂上 → 行在悬停开始那帧正确，但悬停期间不会中途更新。两种退化都不闪。
   - **一次性取证**：本会话首次悬停到受理设备时（反查成功且为受理设备即打，不依赖 buff 行、也不依赖节点已建——单台线圈无 buff 无节点照样取证）打一条 `[Hover] node layout: showId=… logicId=… cfg=…`（先标明头条与家具，随后是 `Obj_Name` / `Text_Name` 的 rect 宽高、锚点、枢轴、本地缩放，名字的字号、BestFit 开关与上下限、对齐、两个溢出模式、颜色，耐久条顶在名字块本地的 y、图标尺寸/等级字号，末尾附两者各自的组件类型名清单），供实机微调布局常量（图标尺寸 / 字号 / 间距 / 默认间距）；反查家具得空则打一条 `[Hover] resolve fail showId=…`（同文去重）——补丁没挂上时这两种行都不会出现，据此区分；头条 prefab 在加密资源里，布局只能实机量。

**悬停稳定性对照**（spec §5.5）：

| 官方行为 | 对我方节点的影响 |
|---|---|
| 重写名字（`SetName`、`SetDisplayName`、`SetCustomName`） | 无，官方只写 `Text_Name` |
| 悬停进出、掉血降档、切楼层、过场隐藏 | 节点是 `Obj_Name` 子节点，自动同步 |
| 紧凑样式的透明度与缩放（防御位 `SlotType=10` 头条固定：`Obj_Name` 上 `CanvasGroup` 透明度 0.5、缩放 0.7，`SetTowerDeviceCompactStyle` 0x303F3F0 仅建条时调用一次） | 缩放继承；透明度被行上的 `CanvasGroup`（`ignoreParentGroups`）隔断，图标不随名字变半透明 |
| 头条销毁、模型重建 | 节点随之销毁，新头条首次显示内容时重建 |
| 官方标签行（`EnsureTagRow` 0x3038F40，也挂在 `Obj_Name` 下） | 各自独立节点；官方标签行与 buff 行都在名字下方，受理对象日后若出现标签行需实机核对是否重叠 |

**开关**：联动增伤不设开关、常开（`Defense.CoilLinkEnabled` 已于 v1.8.0 发版准备时移除，2026-12-03 作者再次确认「不要开关」）。总开关关闭沿用全 mod 现有约定：巡检停、本局已生效的档位保留、重启后干净，本功能不为它开例外。

**修理规则覆盖（`DeviceRepairRule`，2026-11-29 作者实机反馈：线圈与升级过的沙包点「修理」耐久不涨）**：官方修塔先算材料，算不出来直接返回、不修不提示——`AE_RepairTowerDevice.Run`（0x31B1360）→ `TowerRepairMaterial.BuildCost`（0x29125F0）为空即返回 false。两条算料路都按设备配置 ID 查官方表：启用修理零件（GlobalSetting「TowerDeviceRepairPartItemId」.Params1 > 0）时 `GetUnits`（0x2913890）查「TowerDeviceRepairHpPerUnit」.Params3（「id:每件回耐久;…」），表 miss 按 0 件；未启用时 `ConfigManager.FindTowerDeviceRecipe`（0x2FE9200，唯一调用方即官方修理算料）按「产物→设备」查配方，派生等级行无对应产物必 miss。本 mod 注入的行（箭塔 99005、线圈 99006、派生等级行 99112..99155）全没登记——与咬伤规则（§2.7 fixwave6B）同一类问题。修法同套路：① GuardTicker 每 2 秒把本 mod 设备与派生行 id 幂等追加进 HpPerUnit 表（派生行照抄基础设备的值；箭塔/线圈取电锯 36004 的值——作者定；官方静态缓存检测原串变化后自动重析）；② `FindTowerDeviceRecipe` postfix：派生行查不到时返回基础设备的配方。与经验开关无关（可修理性不归 XP 门）。启动打一条 `[Repair] rule partItemId=… hpPerUnit="…" costRatio="…"` 取证，登记后打 `[Repair] hpPerUnit +N 条`。

### 2.10 功能 8：新防御设备「光棱塔」+ 接力支援网 + 扩散（2026-12-01 实现，2026-12-03 重做）

Spec：`docs/superpowers/specs/2026-12-01-prism-tower-design.md`（含原版机制证据与 6 张示意图）；现行设计方案汇总（与磁暴线圈对照）：`docs/superpowers/specs/2026-12-03-defense-towers-design.md`。设备 99007（ResName `P_PrismTower`，防线 Lv4，配方铁皮×3+木片+碎玻璃×4）。

**数值与模型**：攻 40 / 间隔 1.8 s / 射程 6（单塔基础值；每座支援塔 +0.75 格、满配 12，`PrismForward` 每发临时写入）/ 单体 / HP 150 / 待机耗电 5 / 每发 40（支援塔每次支援另扣 20）/ 全部僵尸可咬。模型走 AssetBundle（Ska-Ara《Red Alert 2 - Allied Prism tower》，CC BY 4.0，三处 README 署名；bundle `endlessguard_prism` 5.1 MB，入库同线圈）：总高归一 4.2 m、安装缩放 0.50（世界高 2.1 m，底座直径 0.96 m 恰在一格内）。prefab 五节点 `Body / HeadLower / PillarGlass / MirrorRig(MirrorFrame, MirrorGlass)`——打包时（`PrismTowerBundle.Build`）按 y 切分：1002 在 2.9、1003 在 2.5，面数断言 288/132；镜组绕 Y 10°/s 旋转，螺栓环 / 标志环 / 玻璃柱静止。实证坑：Unity 的 Collada 导入把**第一个 instance_geometry 的网格挂在导入根自身上**（带 unit / up-axis 缩放旋转），导入根不能当容器销毁；dae 原始坐标的横向缩放只有纵向的 66%，底座尺寸要按导入后的包围盒量（DumpParts：Body r 0.962、MirrorFrame 2.899~4.200、MirrorGlass 3.327~4.143）。

**原版机制**（rulesmd.ini + ModEnc，spec §2）：单塔单体直线光束（`[PrismShot]` 120 / ROF 45 / Range 8，无 CellSpread）；支援合束——主塔开火时，副武器射程（=主射程）内最多 `PrismSupportMax=8` 座同类塔向主塔炮口发支援光束（零伤害），支援塔 `PrismSupportDelay` 帧内不能开火、不能支援；伤害 = 主武器 × (1 + 支援塔数 × `PrismSupportModifier` 150%)，线性加算、不链式。原版**无**合束增粗与溅射（散射是光棱坦克三星 `[SuperComet]` 的能力）——增粗与扩散是本 mod 扩展【作者决议】；接力支援、攻速与射程递增是 2026-12-03 的 mod 扩展（原版不链式）。

**攻击方式【作者决议】**：每发实时判定，不是线圈的常驻档位。`PrismForward.PrismFirePatch`（Harmony prefix / postfix / finalizer）挂 `TowerCombatManager.FireDevice`，与功能 5 的 `FireDevicePatch` 同方法、**不挂顺序属性**（光棱塔不在经验名单，另一个补丁读到的 Attack 只影响被 `Award` 丢弃的 xp；`DeviceFired` 由 `ArrowTowerFx` 按家具 id 忽略；无目标跳过时另一个 prefix 的状态无害）：
- prefix（2026-12-03 重做：一座塔一个计时器，支援也算攻击）：非光棱塔一次比较即出；总开关关 → 放行（光棱塔自身不设开关，2026-12-03 作者决议：注入、模型、支援网一律常开）；否则 ① 接力选网——全部其他光棱塔为候选，`PrismForwardMath.PickNetwork` 从主塔逐层外扩：先收直连的（每跳水平 ≤ 5 格且同层 |Δy|≤1.5，按离主塔由近到远），不满 8 座再从已入选的塔往外接，满 8 或连不出去即停，每座记下「上家」（直连 = 主塔，接力 = 它连着的那座塔）；② 射程内没丧尸 → 返回 false 跳过原方法（官方空放照样调 `FireDevice`，不拦的话整张网会被空放轮着清掉计时器）；③ 主塔与每座支援塔都重新走一个攻击间隔：冷却 = 各自间隔 × (1 − 5%N)，主塔读官方刚重掷的 `CurrentIntervalSeconds`，支援塔先调官方 `RerollAttackInterval()` 再预置计时器（每座拿新的随机间隔，主塔才会轮换）；支援塔各扣 `PowerCostPerHit × 0.5 × (1 − 官方 2 组电费折扣)`，直调 `PowerManager.ConsumeStoredPower` + `TowerDeviceComponent.RecordFireConsumption(CombatClockSeconds, 电费)`（战斗面板统计）；④ 置主目标捕获窗口（原方法执行期间第一次 `Zombie.TakeHpDamage` 的丧尸即主目标，`PrismHitCapturePatch`；**`aliveIds` 是全场存活清单不是受击目标**，首版取 `aliveIds[0]` 实机把光束 / 光波 / 扩散画到了远处丧尸身上，2026-12-02 修正；未捕获 = 闪避 / 无命中，本发不扩散不显示）；⑤ 最后两句临时写 `AttackRangeSqr = Range(N)²`、`Attack = Round(40×(1+1.5N))`（AwayFromZero）。N=0 的发不碰计时器、不写射程。没有独立的支援锁定（首版的锁定表 + −0.1 s 余量已删）。
- postfix（原方法正常返回）：N≥2 时对命中点 2 格内、同层、非主目标的丧尸各调一次 `Zombie.TakeHpDamage(Round(合束攻击力×(30%+5%N)))`（N=2 时 40%、N=8 时 70%；固定值、不过护甲、不含天赋——作者 2026-12-03 定），发 `PrismFired`（载荷 `PrismFireEvent`，回收对象，处理器当帧拷贝）。扩散命中的表现同步：扣血后直调 `TowerDefenseShowManager.OnDeviceFired(设备 showId, 丧尸 showId, 受击后 HP/MaxHP)`——它是官方 `FireDevice` 每次扣血后所发 35004 通知的唯一处理者，血条 / 受击反馈 / 音效都靠它，而 `Zombie.TakeHpDamage` 自身只改 HP 字段（首版只扣血，圈内丧尸血条不动，实机「扩散没生效」）。不走 `NotifyGlobal<long,long,float>`：interop 泛型调用与 2026-12-02 夜的全局音量事故时间吻合，不再用。
- 命中音效 `PrismHitSoundPatch`（`TowerDefenseShowManager.PlayStrikeFx` postfix）：官方命中音按设备 ID 只认尖刺 / 电网 / 电锯，mod ID 走默认分支静默；光棱塔命中后调官方 `PlayDeviceHitSfx(电网)` 复用其选音 / 节流 / 音量（游戏音频库无光束类音效，取电网命中音）。
- `Attack` / `AttackRangeSqr` 还原双落点：postfix 在扩散 / 事件之前幂等还原并清 `_pending`（正常路径）；finalizer 兜底（任何路径都跑，含原方法抛异常——Harmony 此时只跑 finalizer；本仓库此前无 finalizer 先例，IL2CPP 运行时未实证，不把还原只押在它身上）。prefix 首行 `if (_pending) return true` 防上一发未还原或嵌套调用覆盖 `_baseAttack`。实机对账：`fire N=1 atk 40→100` 的下一行 base 必须回到 40。
- 官方计时器实证（11-19 build `TickDevices` 0x2910270；2026-12-03 反汇编更正）：设备每 0.25 s 巡检一次，`AttackTimerSeconds`(+0x7C) 是**自上次开火起已过秒数**——每轮 `[rbx+7C] += dt`，够 `CurrentIntervalSeconds`（`RerollAttackInterval` 0x30CB2B0 = 配置间隔 × `RandomFloat(0.8, 1.2)` × (1 − 天赋)，只写 +0x80）就减掉阈值、重掷、`FireDevice`，最多 4 发追帧；**调用前不看有没有目标**；电网供电时阈值 = 间隔，备用电时 ×2。所以「下一次开火提前到 间隔×(1−c)」= 把计时器预置成 间隔×c。（旧文「`[rbx+7C]-=dt`」方向记反，「被跳过的塔丢一整发」的结论不变。）

**特效**（`ModShared/PrismFxGeo / PrismFxRig / PrismFxPainter`，离线自测 `EGPrismSelfTest` 共用同一份源码：几何断言 + 标定相机 28 帧 + `prism_review.py` 与原版并排审核图）：待机镜组旋转（节点经 `Finalize` 归入 `State01`，按名递归找，`Transform.Find` 实机落空）+ 能量柱辉光 / 镜面辉光片 additive 透明度呼吸（周期 2 s，警戒幅度 +50%；暗玻璃上只改反照率看不出变化，实机修正）+ 玻璃材质 `_BaseColor` 亮度在 [0.8,1.0] 同步呼吸（LDR 下不能超 1）；开火 0.5 s = 充能 0.08（竖直细光束自底座升到出射点 + 塔顶闪白）→ 主光束 0.27（三层直线 8%/4%/1.5% 塔高、宽度 ×(1+0.15N)、屏幕最小 8/4/2 px；支援光束由主塔统一画；命中闪白 ZTest Always 盖在躯干上）→ 收束 0.15；N≥2 时贴地冲击光波（0.35 s 外缘半径 0.2→2 格 = 判定半径，亮环贴外缘；自测断言终态世界半径 = 判定半径）+ 散射光束（宽=核心 30%，0.12 s）；开火时镜组锁角。网格对象一次性创建、每帧原地重填（线圈版每帧 new Mesh）。

**六件事**：`ModDevices.Prism` 登记（图标落盘 / 被咬 / 修理规则自动覆盖）；表注入成功当拍即 `PrismTowerModel.Arm()`（不等下一 tick）、`DeviceModel.Finalize`（罩体 2.0×4.2×2.0 局部）、`ArrowTowerModel.SupplyCore` 分流、`PrismTowerModel` 含退菜单后资源回收自愈（同线圈）。不进经验名单，不注册悬停 buff 来源。悬停名字与 Alt 选中由 `ModDeviceHover`（`Furniture.CanShowOnHit` postfix）放行：官方只在「配置行绑定了家具事件 / 剧情激活 / 操作按钮非空」时才显示，mod 设备没有事件，光棱塔满血时唯一常驻按钮是「移植藤蔓」，装上后按钮消失即永不显示（实机根因，2026-12-03；箭塔 / 线圈装藤蔓同病）。

**实机验证（2026-12-03，作者确认）**：装藤蔓后悬浮名字与耐久条恢复；合束 N=6 满编、主塔轮换；射程 9 生效（命中在 7.5~8 格）；扩散扣血 `diffusion dmg=160 … hp 1170→1010`；命中音效。六件事中修理 / 被咬 / 搬动拆除未逐项回报，无异常报告。离线：单测 222/222、编译 0 错误、离线自测 PASS、线圈自测回归 PASS。
  上列为当日**旧锁定版**（射程 9 直连 + 支援锁定）的结果；同日随后按作者决议改为接力支援网 + 单一计时器（见上）。**新模型实机（2026-12-03 22:24，7 塔对尸潮）**：trace 实证 `fire … N=6 atk 40→400 rng=10.5 supCost=20×6`，12 发间隔 1.03 / 1.28 s（名义 1.8 s × 0.7 = 1.26 s 落在 0.25 s 巡检档上；旧版约 1.45 s），扩散 `dmg=240`（= 400 × 60%），全程无 `idle`、无 `prefix:` / `spend:` 告警。**没验到的**：主塔轮换与接力光束——该场其余 6 塔耐久不足、随后断电，自己开不了火，12 发全由同一座塔当主塔（作者确认是塔的状态，不是机制）。自证行：`[Prism] fire … N=<n> atk 40→<合束> rng=<射程> supCost=<每座电费>×<n> sup=[…]`、`[Prism] idle …`（射程内无丧尸、不当主塔）。

## 3. 代码结构（规划，实现时落地）

| 文件 | 职责 |
|---|---|
| `EndlessGuardPlugin.cs` | 入口：cfg 开关、Harmony 挂钩总装、防盗署名气泡接线 |
| `FallBlocker.cs`（暂名） | 功能 1：FallMapPoint prefix + 拦截计数自证 |
| `FallRestorer.cs`（暂名） | 功能 2+3：读档后四步清账 + tag 剥除 + trace |
| `ScavengePlans.cs`（暂名） | 功能 4：数值总表/篮子/降档**代码单源**；Talent+ConditionSet 表注入；洞察注册表追加；GameSetting 写入与重载兜底 |
| `DeviceXpMath.cs` | 功能 5 纯数值内核：曲线/成长目标/经验结算/巡检漂移判定/校准熔断器（零游戏依赖，单测直测） |
| `DeviceXpStore.cs` | 功能 5 经验账本：mod 本地 JSON 原子读写（tmp+rename）/损坏容错（单测直测） |
| `DeviceXpRuntime.cs` | 功能 5 运行时：四锚点补丁 + 入账 Award + 升级生效 ApplyLevel + 2s 巡检对账 + XP 门与 cfg 旋钮接线 |
| `DeviceXpHover.cs` | 功能 5 悬停：PushTowerDeviceHoverName postfix 同通道重推等级进度（样式A） |
| `ArrowTower.cs` | 功能 6：99005 四表注入 + 防线 Lv4 解锁登记（幂等+哨兵重放） |
| `ArrowTowerModel.cs` | 功能 6：程序化木塔 prefab + LoadGameObject×3 postfix 供货（spike 结论在类头） |
| `ArrowTowerFx.cs` / `ArrowTowerFxMath.cs` | 功能 6：索敌动画/后坐/追踪箭矢逐帧层 + 其纯函数内核（单测直测） |
| `CoilLinkMath.cs` | 功能 7 纯数值内核：在场台数→档位→倍率/含 buff 攻击力（零游戏依赖，单测直测 28 项） |
| `CoilLink.cs` | 功能 7 运行时：2s 巡检、`AppliedTier` 档位状态、写配置行、调官方 `OnInit` 重读、行/组件漂移核对、收敛熔断、trace；联动悬停内容来源 `HoverBuffs` |
| `DeviceHoverContent.cs` | 功能 7 悬停内容来源注册表：`Register(Provider)` / `IsCandidate` / `Build`（输入家具 → 若干 buff 条目，图标 + 等级） |
| `HoverIcons.cs` | 悬停 buff 图标：内嵌 PNG 首次取用解码成 Sprite（缺失/解码失败返回 null 并落 trace） |
| `DeviceHoverRow.cs` | buff 图标行的节点构建与排布：行/格子/图标节点、等级文本克隆、耐久条顶实测与居中、布局常量 |
| `DeviceHeadBarExt.cs` | 功能 7 弹窗扩展：`FurnitureHeadBar.ShowHp` / `OnLogicUpdate` 两处 postfix + 自有 buff 图标行（`EG_HoverBuff`，`Obj_Name` 子节点）的登记/刷新/清理 + 一次性布局取证 trace |
| `DeviceRepairRule.cs` | 修理规则覆盖：本 mod 设备与派生行 id 追加进官方 HpPerUnit 表（每 2s 幂等复核）+ `ConfigManager.FindTowerDeviceRecipe` postfix（派生行回退基础设备配方）+ 一次性规则取证 trace |
| `PrismTower.cs` | 功能 8：99007 四表注入 + 防线 Lv4 解锁（幂等+哨兵重放） |
| `PrismTowerModel.cs` | 功能 8：bundle prefab 供应（LoadGameObject postfix 分流）、按节点名绑 URP Lit、根契约、挂特效、退菜单后资源自愈 |
| `PrismTowerFx.cs` | 功能 8：特效组件（镜组旋转 / 呼吸 / 警戒扫描 / 订阅 PrismFired 画开火） |
| `PrismForward.cs` / `PrismFireEvent.cs` | 功能 8：FireDevice prefix/postfix/finalizer（接力选网、无目标跳过、合束写 Attack / AttackRangeSqr、支援塔扣电与冷却、扩散、事件） |
| `PrismForwardMath.cs` | 功能 8 纯数值内核：合束 / 扩散比例 / 射程 / 冷却 / 增粗 / 范围判定 / 接力选网（单测 60） |
| `ModShared/PrismFxGeo.cs` / `PrismFxRig.cs` / `PrismFxPainter.cs` | 功能 8 共享特效源码：直线光束点列 / 光波环 / 台架 / 绘制器（离线自测与运行时共用） |
| `ModShared\WelcomeTip.cs` | 共享源码（csproj 链入，套件统一防盗署名） |

## 4. 配置项（com.local.survivallog.endlessguard.cfg）

| 键 | 默认 | 说明 |
|---|---|---|
| `PreventNewFalls` | true | 拦截全部新沦陷（三模式通吃） |
| `RestoreFallenPoints` | true | 读档后恢复已沦陷交易点/探险图（营地按剧情链状态区分） |
| `ExtendScavengePlans` | true | 注入 11 条拾遗扩展条目（含注册表追加+内容层落表） |
| `GrantPlanId` / `GrantPlanIds` | 0 / 空 | 购买丢卡补授（单卡/逗号多卡；进档一次自动补入不扣点，补完自清） |
| `Defense.XPEnabled` | true | 设备经验总开关：false=入账/等级属性/巡检对账/悬停全停（已生效属性本局保留，重启读档还原官方） |
| `Defense.XPMultiplier` / `XPThresholdScale` | 1.0 / 1.0 | 经验倍率 / 阈值缩放（基线 1200/3600/8400/16800） |
| `Defense.MaxLevel` | 5 | 等级上限（1~5；只封顶今后升级，只升不降） |
| `Defense.KillBonusRatio` / `SandbagXPRate` | 0.5 / 2.0 | 击杀追加比例 / 沙包承伤经验倍率 |
| `Defense.WeaponAtkStep` / `WeaponIntervalStep` / `WeaponHpStepRatio` / `WeaponDefFactor` | 0.15 / 0.08 / 0.30 / 0.90 | 武器类每级攻/间隔/血/受伤系数（spec §3.5 定值；改动经巡检 2 秒内重算） |
| `Defense.SandbagHpStepRatio` / `SandbagDefFactor` | 0.25 / 0.88 | 沙包每级血/受伤系数 |
| `Defense.TowerRangeStep` | 0.55 | 箭塔射程每级 +格数（箭塔 HP 步长 0.15 与减伤 1.0 为 §4.1 裁定值，不入 cfg） |
| `Defense.ShowLevel` | true | 悬停等级显示（Task 9 绑定） |

不设开关、常开（只受总开关约束）：箭塔、磁暴线圈、光棱塔三台设备（注入 + 模型 + 特效）及其联动增伤、接力支援网。`Defense.ArrowTowerEnabled`、`Defense.TeslaCoilEnabled`、`Defense.CoilLinkEnabled`、`Defense.PrismTowerEnabled`、`Defense.PrismForwardingEnabled` 均已撤除（线圈联动 2026-12-02，其余 2026-12-03；作者决议「不要开关，装上即生效，不喜欢就卸载」），cfg 文件里残留的旧键 BepInEx 自动忽略。

剥倒计时 tag 无条件执行、物资份数完全按官方"探索物资"难度档（2026-10-25 作者定案：StripPendingFallTags/RichnessStep 撤除）；旧 cfg 文件里的孤儿键 BepInEx 自动忽略，无需手清。

注意 cfg 首跑固化坑（CabinetEverywhere 教训）：新键上线时旧 cfg 缺键给默认值并日志提示一次。

## 5. 与 PlanPick（生存规划自选）的兼容（作者指定必保，2026-10-24 源码级确认）

**零耦合原则**：两 mod 互不引用、无加载顺序依赖、任一卸载自动还原。兼容面四要素：

1. **目录可见性**：PlanPick `PlanCatalog.Build` 读 `cm._Config_Talent_Dict` 运行时活表，过滤 `Type==2 && Available==1` → 注入行天然入目录。PlanCatalog 惰性一次构建（首次规划页打开），本 mod Awake/Start 即注入 → 恒早于。
2. **解锁日展示**：新条目不进池 → `unlockDay=null` 走 `ShowUnpooled`（**默认 true**，展示）。真实日期门由 PlanCatalog 原生逻辑从 ConditionSet 读出（`SurvivalToDay > 0` → 卡面文案"生存至第100天"，PlanCatalog.cs:112）。
3. **锁定判定**：PlanState 走官方 `ConditionSetManager.CheckConditionSet`（PlanState.cs:135）→ 新条件集行自动生效。
4. **系列归属**：条件集 Source=`PlanLvGate_*` + 单前置 → PlanPick 链式系列推导自动归入"超市拾遗/医院踏勘/学校摸排"同组二级筛选（LCP 匹配）。

**已知交互（非缺陷，明示）**：PlanPick 自选翻倍（CostMultiplier 默认 200%）对非今日候选恒生效 → 新条目实付 = 表价 ×2（30→60 … 62→124，全买约 988 点）。符合后期点数回收定位；作者可调 PlanPick 的 CostMultiplier 全局调节。

## 6. 红线与边界

- **营地按剧情链状态区分**：campState=Evacuated(5)/Lost(6) 不恢复（撤离剧情链一致性）；campState=None 的日程沦陷营地照常恢复（2026-10-25 诊断定案，§2.6）；
- **不回滚已触发的一次性事件**（沦陷广播/遗产事件是历史新闻）；
- **不进官方随机池**（本地化键缺失 + 池污染，§2.5.5）；
- **不设数量层**（2026-10-25 撤除：物资份数完全按官方探索物资难度，零接触官方函数）；
- **孤儿 ID 风险**：买了新条目后卸载本 mod，SaveCache 留下无表行 ID——官方 `OnInitBuffs` 对缺行容错**必须装机验证**（实测前不得发布）；
- B 方案（运行时清 Config_EndlessTier 三张点名表）v1 不做，实测碍眼再议；
- 版本号作者定；本 mod 不进 publish.ps1 白名单直至作者发话。

## 7. 验证方案（硬规则 10：先实机再报"修好"）

1. 复制有沦陷点的无尽存档当测试档；
2. 装机启动 → 查 trace 自证（拦截计数/恢复点清单/剥 tag 数/注入条目数/注册表重载结果）；
3. 重开地图：沦陷点恢复可交易/可探险、无人机入口在、倒计时消失；连玩数日无新沦陷（跨阶段边界重点看）；
4. PlanPick 自选页：11 张新卡可见、D100 前锁"生存至第100天"、前置链与二级归组正确、购买走官方链扣点成功；
5. **注册表生效**：买 1 张新卡 → 探针读 `GetDiscoveryLv(图)` 返回值 +1；
6. **追加波**：买卡 → 进图 → 全图柜子出现该级新解锁物品（篮子/压轴货可见）；
8. 篮子物品与现有池程序化去重校验（零重复进池）；
9. 卸载测试：删 DLL 重进 → 旧档无异常（孤儿 ID 容错验证）。

**装机待定项（探针 5 分钟出数，不猜）**：①医院/学校 `FurnitureLootRefreshInterval=0` 语义（不回填 or 跟随地面周期——若是不回填属官方侧疑点，单独报作者定夺是否顺手修）；②每图柜子实体数（场景数据在加密 bundle，静态拿不到）。

## 8. 实证档案（改挂钩点/游戏更新时必查）

- **挂钩点**（实现时同步 `tools/gamekb/moddeps.json`，硬规则 11）：
  - Harmony prefix：`EndlessManager::FallMapPoint`（私有，0x264CD90）
  - Harmony postfix：`EndlessManager::Initialize(GameSaveData, GameMode)`（0x2653EE0）
  - （已撤）`DifficultyTools::RollExploreLootCopies` postfix——2026-10-25 数量层移除，官方函数零接触
  - 兜底（如需）：`ExploreDiscoveryTools::GetDiscoveryLv`（0x2825E80）/ `_registryLoaded` 静态字段重载
  - 功能 5 四锚点（2026-10-30，签名钉死见 DeviceXpRuntime 类头）：prefix `FurnitureDurabilityComponent::TakeDamage(Int32,Boolean,String,Boolean)`；postfix `TowerCombatManager::FireDevice(Furniture,TowerDeviceComponent,IReadOnlyList<Int64>)` / `TowerCombatManager::ApplyZombieBite(Zombie)` / `TowerCombatManager::HitZombieByWreck(Furniture,Zombie,Int32,Boolean)`
  - 功能 5 悬停：postfix `Furniture::PushTowerDeviceHoverName(Boolean)`（0x306AAB0，10-23 RVA）
  - 功能 6 模型供货：postfix `BattleResource::LoadGameObject` ×3 重载（现行 RVA 见 ArrowTowerModel 类头 spike 结论；10-23 gamekb 的 0x2EE3910 已漂移）
  - 功能 7 悬停：postfix `FurnitureHeadBar::ShowHp(Int32,Int32,Boolean,Int32)`（0x3040070，**实机 11-26 构建 RVA**）
  - 功能 7 悬停：postfix `FurnitureHeadBar::OnLogicUpdate(Single)`（0x303BD10，**实机 11-26 构建 RVA**）
  - 修理规则覆盖：postfix `ConfigManager::FindTowerDeviceRecipe(Int32)`（0x2FE9200，**实机 11-26 构建 RVA**；全游戏唯一调用方＝官方修理算料）；数据注入 GlobalSetting「TowerDeviceRepairHpPerUnit」.Params3（追加本 mod 设备与派生行）
  - 功能 7 非挂点调用：`TowerDeviceComponent::OnInit(Int32)`（0x30CC820，实机 11-26 构建 RVA；官方公开方法，由 `CoilLink` 巡检直接调用重快照组件攻击力，不走 Harmony）
  - 功能 8 开火补丁：prefix / postfix / finalizer `TowerCombatManager::FireDevice(Furniture,TowerDeviceComponent,IReadOnlyList<Int64>)`（与功能 5 的 FireDevicePatch 同方法，第二个补丁；不挂顺序属性，顺序无关已论证，见 PrismForward 类头）
  - 功能 8 非挂点调用：`Zombie::TakeHpDamage(Int32)`（扩散伤害直调，不挂不改）；`TowerCombatManager::TickDevices`（0x2910270，11-19 build）只读实证：计时器往上加、调 `FireDevice` 前不看目标；2026-12-03 起另直调 `TowerDeviceComponent::RerollAttackInterval()`、`PowerManager::ConsumeStoredPower(Single)`（static `GetPowerCostGroupRatio`）、`TowerDeviceComponent::RecordFireConsumption(Single,Single)`（支援塔的冷却与电费）
- **沦陷链地址**：ApplyFallenMapPoints 0x2649140 / RecomputeTier 0x265BB80 / OnDayChanged 0x26586F0 / OnCasualDayChanged 0x26578C0 / TrySealTradeAccess 0x2665FC0 / IsCampFallen 0x2654390
- **洞察/刷货链地址**：ExploreDiscoveryTools.GetDiscoveryLv 0x2825E80 / EnsureRegistry 0x2825710 / GetInsightMapForCard 0x2826440；FurnitureLootManager.RefreshForCurrentMap 0x26D2DC0 / AppendDiscoveryWave 0x26D1BB0；GroundLootManager.RollAndSpawn 0x26E9D20 / SpawnForCurrentMap 0x26E9F50 / SpawnOneAnchor 0x26EA440；FurnitureLootTools.FillRandomLoot 0x283D600；DifficultyTools.RollExploreLootCopies 0x31BC080
- **字段偏移**：GameSaveData.FallenMapPointIds @0xE0（List\<Int32\>，访问器内联属正常）；Config_Furniture：LootRandomGroupId@0x128 / P1-P4 角色变体池 0x12C-0x138 / LootRandomCount@0x13C
- **counter/GameSetting 键**：counter `endless.fall_tier_<点ID>`、`furnitureloot.discoverlv.<图>`、`furnitureloot.basefill.<图>`；tag `EndlessAllTradePointsFallen`、deferred fall 前缀=运行时读 `EndlessManager.TAG_DEFERRED_FALL_PREFIX`；GameSetting `ExploreInsight_Maps/Cards_<图>/LvGate_<图>/Ramp_<图>`
- **表锚点**（gamekb 2026-10-23）：Config_DifficultyParam ParamType=6 四档 1.3/1.0/0.75/0.5（预设 Levels 六维数组）；Config_Talent 31601-31605/31621-22/31631-32 既有系列；Config_ConditionSet PlanObtainGate_*/PlanLvGate_*；Config_MapPoint 超市 1004/医院 1005/学校 1002（刷新参数见 §2.5.1）；Config_RandomGroup 三图池与 DiscoverLvList 门槛分布
- 工具沉淀：`tools/_fall_probe.js`（方法地址反查，改读 gamekb）、`tools/_owner.js`（地址→所属方法，已改 gamekb 永久副本）、`tools/_lit.js`/`_lit2.js`（字面量槽查值，坑：JSON 字段小写 value/address）

## 9. 迭代维护清单（改本 mod 时同步更新）

- 沦陷/洞察机制相关改动 → §2 必须附实证依据（反汇编/探针），不许凭猜测改；
- 数值调整 → §2.5.2/2.5.3 总表是**代码单源**，三处同步：本文档、ScavengePlans.cs 常量、（如发版）CHANGELOG；
- PlanPick 兼容四要素任一断（目录时机/ShowUnpooled 语义变更）→ 重新源码级确认；
- 每次发版在根 CHANGELOG.md 补一节；改挂钩点必须同步 `tools/gamekb/moddeps.json`。
- 2026-10-24 实现落地：四功能块按本设计实施，装机验证清单见 plans/2026-10-24-endless-guard.md Task 8；moddeps 已同步。
- 2026-10-24 终审建议修4条（final-review ②）：④剥缓刑tag 移出 RestoreFallenPoints 门控（StripPendingFallTags 独立管，③剥封印留 Restore 门内=沦陷语义不变）；IsCampMapPoint 异常 fail-closed 改按营地留沦陷；ApplyContent 降档汇总 trace 改实写计数（demoted）；删 GuardTicker.PlansInjected 死符号。挂钩点未动（moddeps 无需更新）。
- 2026-10-25 T列表显示修复：作者截图实锤官方"已激活生存规划"列表把 Talent 行 `Name`/`Dec` 字段当本地化键走 `GetLocalText→GetLocalTxt`（0x2F67320），字典 miss 分支 `mov rax,rbx` **原样透传输入串**（对照 `ToConstantTextOrExposeKey` 0x2971BF0 miss 返 `string.Empty`，T列表非此路）。修法=Inject 改 upsert，`Name=p.Name`、`Dec=Dec_Local 同文案` 直接写字面中文，透传即正确显示，无需注入本地化表；PlanPick 读 `Name_Local` 不受影响。
- 2026-10-25 购买丢卡真根因（·六/·七/学校·三 三连定案，推翻此前"撞表重建窗口"归因）：官方购买链 `OnBuySurvivalPlan`(0x2833A30) 先扣点(0x2833BA6)后唯一落档点=`SurvivalPlanningComponent.AddBuff`(0x30187A0)；AddBuff 主门(0x3018A75 gate)=`BuffID>0 ∨ id==32111 ∨ GetInsightMapForCard>0 ∨ 在组件静态数组`，门不过**静默 return（点已扣卡不加零报错）**。`GetInsightMapForCard`(0x2826440) 只查 `_mapByCard` 反向表（静态偏移 0x18）——本 mod 此前只补 `_cardsByMap` 正向表，反向缺项→三次丢卡。修法=AppendRegistry 每轮同步反射补 `_mapByCard[卡]=图`（幂等，防 EnsureRegistry 重建换对象每轮重取实例）；两张已扣点卡经 `GrantPlanIds`（多卡补授 cfg，逗号分隔）免费补回。过门后官方链自动走全：+0x40 激活表 Add→RecordInsightBuy(0x2826A90)→NotifySurvivalPlanningUpdate(0x301D510, T列表即时刷新)；静态数组(bpl=1)尾段仅多背包扩格 ApplyBagGridExpansion，洞察卡无需。
- 2026-10-25 晚 官方管道锚点实弹翻车+回滚（教训入库）：465 项事故根因=启动竞态（注入完成 22:26:31，PlanPick 目录抢在 :29~:31 帧隙构建且终身缓存不重建）。曾按作者方向"复用官方方案"改挂官方装表 async 状态机 `ConfigManager.<Initialize>d__256`（MoveNext 0x30A4E70，E8 证调用方=EnterMain+LogInitFailure）步进随行注入、废 GuardTicker——**实机部署即翻车**：~10Hz 无限重注（2 分钟 1.3 万行），tier清空/篮子同被反复重放，表每步被重建回官方态，游戏卡在加载（疑似装表中途注入破坏加载→Initialize 重试循环，LogInitFailure 正是重试调用方），杀进程回滚。**结论：装表进行中禁碰表；巡检的静默失败期（表 null 即 return）恰好天然避开装表窗口，这是它整个下午稳定的原因。**回滚后 GuardTicker 恢复（Tick→OnConfigStep 更名保留，registry 表未齐 NRE 改同文 once-latch 保留）。465 事故的真正修复落在 PlanPick 侧目录行数失效复核（其 DESIGN §11）——注入晚到 2s 内目录自动重建，竞态后果消除。免巡检方向若再试：锚点改 `GameEntrance.EnterMain` 续体（Initialize 完成、表稳定后才推进），且必须先离线论证其状态机不被逐帧泵。
- 版本与发版（2026-10-28 起，v2 迁移后）：版本号单源=本仓 csproj <Version>（作者定义）；单 mod 发版=本仓 .\release.ps1；ModShared 改动源=中枢仓 suite\ModShared（push_modshared 推送）。
- 2026-10-30 功能 5/6（设备经验升级+箭塔）落地（Task 1-8 分八次提交，机制记录见 §2.7/§2.8）：曲线/账本/四锚点/巡检熔断/悬停/四表注入/程序化模型/动画弹道，单测随 Task 1/4/8 逐层入库（DeviceXpMath/DeviceXpStore/ArrowTowerFxMath 三组契约测试）。
- 2026-10-30 Task 9 cfg 收尾：spec §3.5 全表 13 键接进 `Defense.*`（EndlessGuardPlugin.Load 绑定，DeviceXpRuntime 属性直取 ConfigEntry.Value；步长类经巡检 2 秒重算，`MaxLevel` 夹在 [1,5] 只封顶今后升级）；`Defense.XPEnabled` 门（XpOn()）贯穿四锚点+悬停+巡检，XP 关时塔 FX 喂养照走。DeviceXpMath 成长函数步长/上限参数化（可选参数默认值=spec 定值，老调用零改动）。文档三件（README/DESIGN/CHANGELOG）同步；版本号留作者定号（csproj 不动）。
- 2026-11-29 功能 7（磁暴线圈联动增伤 + 悬停弹窗扩展）落地（Task 1-4，机制记录见 §2.9）：纯数值内核 `CoilLinkMath`（单测 +40）/ 状态式巡检写配置行 + 官方 `TowerDeviceComponent.OnInit` 重读（`CoilLink`，零组件直写、稳态零写入、收敛熔断）/ 悬停自有节点与两处 postfix（`DeviceHoverContent` + `DeviceHeadBarExt`，取代已退役的"补推 1114"名字通道，§2.7 第 4 点旧表述同步纠正）；新增 cfg `Defense.CoilLinkEnabled`；csproj 补三个 interop 引用（`UnityEngine.UI` / `UnityEngine.UIModule` / `UnityEngine.TextRenderingModule`）。文档三件（README/DESIGN/CHANGELOG）与 moddeps（harmony +2、apis +1）同步。**全部运行时行为（巡检写行、官方重读、悬停节点显示与布局）尚未实机验证**，待作者按 spec §8 九步实机；布局常量（4px 间距/字号/宽 240）等第 1 步取证后微调；版本号留作者定号（版本号不动）。
- 2026-11-29 实机验证反馈两项修复：① 联动行文案改为相对原伤害的总量（2 台 120% / 3 台 150% / 4 台 200% / 5 台 300%，作者更正，推翻此前「+增量」写法；spec §5.3 同步）；② 修理规则覆盖 `DeviceRepairRule`（线圈、箭塔与升级设备点「修理」耐久不涨，机制见 §2.9 末）。
- 2026-11-29 悬停联动 buff 改为图标显示（作者实机反馈：后期会叠加其他状态/buff，悬浮大字观感差）：文本节点 `EG_HoverExt` 换成 buff 图标行 `EG_HoverBuff`（单个图标 + `Lv.N`，不画档位格，排在名字与耐久条之间），内容来源改为输出 buff 条目（`HoverBuff`）；`CoilLinkMath` 去掉百分比/文案函数（单测 28/28）；新增 `HoverIcons` 与内嵌图标 `eg_buff_coil_link.png`（占位图，换文件即换图）；csproj 补 interop 引用 `UnityEngine.ImageConversionModule`。作者 2026-11-29 实机确认显示正常。布局常量：图标 28 / 字号 20 / 名字文字底到耐久条顶间距 55（行中心 −37.5；settled 取证实测耐久条顶在名字块本地 −63.38、`Obj_Hp` 192×29，常量推算 −65，偏差 1.6）。首次实机（22:35）暴露两点并已修：① `Texture2D.LoadImage` 在本机 interop 下 JIT 失败（`ReadOnlySpan<T>.GetPinnableReference` 签名不一致），改走 `LoadImage_Injected` 直调；② `Obj_Hp` 容器顶边在名字上方（实测 +14.57），耐久条顶改量 `Img_HpValue`。第二次实机（22:44）悬停即闪退：直调 `LoadImage_Injected` 时首参误传 il2cpp 托管指针 `Pointer`，原生层当 `Texture2D*` 解引用 → AccessViolation（`ErrorLog.log` 栈顶）；该 icall 走委托直调，官方包装传的是 `MarshalledUnityObject.MarshalNotNull(tex)`=原生指针 `m_CachedPtr`（反汇编实证 `MarshalNotNull` = `mov rax,[rcx+0x10]`），已改传 `m_CachedPtr`。同轮：行位置改为常量（运行时实测 `Obj_Hp`/`Img_HpValue` 顶边均为 +14.56，不可用），取证 trace 增加 show/settled 两条并带血条节点矩形（`HpGeometry`），供调 `HpGap`；其余全部 interop 调用已用 Cecil 逐个核过，只有 `LoadImage` 一条走 icall 委托路径。

- 2026-12-01 功能 8（光棱塔 + 支援合束 + 扩散）落地（机制见 §2.10）：spec `docs/superpowers/specs/2026-12-01-prism-tower-design.md`、计划 `docs/superpowers/plans/2026-12-01-prism-tower.md`；bundle `endlessguard_prism` 入库（同线圈）；新增 cfg ×2；csproj 链入共享源码 PrismFx×3；`TeslaFxRig.PixelSize` 改 internal；`selftest.ps1` 加 `-Method`；三处 README 补 Ska-Ara 署名（线圈此前缺失，一并补）。**实机验证待作者执行**。
- 2026-12-03 功能 8 机制重做（作者决议）：接力支援（每跳 ≤ 5 格、同层、整网 ≤ 8 座）取代「射程内直连 + 支援锁定」；一座塔一个计时器（支援也算攻击），删锁定表；射程内无目标不当主塔；射程 6 + 0.75×N（满配 12，每发临时写 `AttackRangeSqr`）、冷却 ×(1 − 5%N)、扩散 30%+5%×N；单发 40、支援塔每次 20、待机 5；数值内核单测 60、离线全量单测 246/246、编译 0 错误。实机数值已验（射程 / 攻速 / 扩散 / 支援耗电，见 §2.10）；主塔轮换与接力光束待塔修好、供电恢复后再验。
- 2026-12-03 合并 feat/prism-tower 进 main 后，按作者决议「不要开关，安装 mod 就生效，不喜欢就卸载」移除全部防御设备开关：`Defense.PrismTowerEnabled`、`Defense.PrismForwardingEnabled`、`Defense.ArrowTowerEnabled`、`Defense.TeslaCoilEnabled`（注入、模型、特效、支援网一律常开，只受总开关约束）；同批清掉 v1.8.0 遗留的 `Defense.CoilLinkEnabled` 文档与注释残留。单测 246/246、编译 0 错误。

## 10. 防盗署名气泡（套件统一）

- `Load()` 末尾调用 `SurvivalLog.ModShared.WelcomeTip.Install(Log)`（共享源 `ModShared/WelcomeTip.cs`，csproj 已链入）。
- 行为与去重规则见 FridgeChill DESIGN §10（GameObject `SurvivalLog.WelcomeTip` 去重，套件 mod 装多个只弹一条）。文案单源 `WelcomeTip.Text`，改后全套件重编。
- 2026-10-25 深夜二版 免巡检方案落地（作者追责后按正确用法重做）：锚点改 `GameEntrance.<EnterMain>d__0.MoveNext`（0x2954C90）=官方装表完成事件。离线三重论证：①结构——d__0 仅一个 awaiter（唯一 await=Initialize，+0x32a），AsyncVoidMethodBuilder，**AsyncUniTask 泵包装器 0 个**（坏锚点 d__256 有 15 个，即其 MoveNext 可被持续泵的机器）；②指令（Iced）——call Initialize→GetAwaiter→挂起分支（AwaitUnsafeOnCompleted 注册续体后跳尾 return），续体=GameSaveManager.Initialize/FmodManager.OnLoadBank 等装表后启动序列；③实机——当晚 23:47 巡检版证明装表完成后表稳定（注入落表整局零重放）。安全边界：装表中 EnterMain 挂起、postfix 零调用（首版翻车窗口从构造上排除）；失败模式有界（挂载失败=缺卡不崩不循环）。GuardTicker 再次移除，注入/注册表/篮子/降档全部走 ConfigLoadPatch→OnConfigStep（幂等）。moddeps.apis 记入锚点+禁改 d__256 警示。
- 2026-10-26 凌晨 EnterMain 锚点二连翻车，免巡检二版回滚+铁律定案：离线三重论证（结构/指令/实机表稳定）后上机的 `GameEntrance.<EnterMain>d__0.MoveNext` 锚点实弹=**装表后启动序列卡死黑屏**（进程活、webview 活、窗口黑，内存卡 1.09GB&lt;健康 1.4GB+，注入本身 11/11 正常完成）。连同 d__256 事故定案真根因：**HarmonyX detour 挂编译器生成的 async 状态机 MoveNext 本身不可靠**——此类方法靠 XMM 非易失寄存器+栈保活状态机数据，蹦床不完整保存即静默损坏（两次均"锚点选对、钩法致死"）。铁律：async MoveNext 一律禁挂；免巡检迁移动候补锚=装表后续体里的**常规方法**（如 GameSaveManager.Initialize，与套件在役补丁同类），须离线论证全调用方+呈作者批后才上机。GuardTicker 回归（已第三次回到巡检版），PlanPick 行数失效复核继续在役（465 事故的用户可见修复，装机实证 476/476）。验证纪律升级：**进程活着≠启动成功**，必须核到"菜单达成"签名（内存≥1.3GB+PlanPick State_Web 行+表 mod 尾声行）。
