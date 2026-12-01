# 光棱塔 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 复刻红警 2 光棱塔为新防御设备 99007：单体直线光束，7 格内其他光棱塔支援合束（每座 +150%、最多 8 座、支援塔锁定 1.8 s），支援 ≥2 座时命中点 1.5 格内扩散固定 40% 伤害，带增粗 / 支援光束 / 冲击光波 / 散射光束特效。

**Architecture:** 模型走外部资产 + AssetBundle（同线圈）；攻击机制不复用 `CoilLink`——新增 `PrismFirePatch` 挂 `TowerCombatManager.FireDevice`，每发在 prefix 内临时写组件 `Attack`、**finalizer** 还原、postfix 结算扩散并同帧发事件给 `PrismTowerFx`；特效源码放 `ModShared/PrismFx*.cs`，离线自测与运行时共用。

**Tech Stack:** BepInEx 6 IL2CPP、HarmonyX、Unity 6000.2.7f2（URP 17.2）、xUnit（net6.0 单文件链接）、PowerShell 调 Unity 批处理。

**Spec:** `docs/superpowers/specs/2026-12-01-prism-tower-design.md`

## Global Constraints

- 分支：`feat/prism-tower`（`git switch -c feat/prism-tower`，工作区既有未提交改动随行，不 stash、不回退）。
- 设备 ID **99007**，ResName **`P_PrismTower`**，解锁防线 **Lv4**；配方 20004×3、20005×1、20002×4。
- 塔数值：Attack 40 / AttackInterval 1.8 / AttackRange 7 / MaxHitTargets 1 / BurstCount 1 / FurnitureHP 150 / PowerCost 8 / PowerCostPerHit 30 / MaxAttackers 2 / SelfDamagePerBite 0 / IsElectrical true / ElectricalType 1 / SlotType 10。
- 合束：`Round(40 × (1 + 1.5 × N))`，N 夹到 0..8；取整 `MidpointRounding.AwayFromZero`。扩散：N ≥ 2 时 `Round(boosted × 0.4)`，半径 1.5 格，同层 |Δy| ≤ 1.5 m，主目标除外，不含天赋。增粗 `1 + 0.15N`。
- 支援候选：同层（|Δy| ≤ 1.5）、水平距离 ≤ 7（含边界）、未锁定、非自身，按距离升序取 8，同距按下标。
- 模型：总高归一 **4.2 m**，安装缩放 **0.50**（世界高 2.1 m）；罩体 `Shape(box 2.0×4.2×2.0, center (0,2.1,0), headBarY 4.6, centerY 2.0)`。
- 镜组切分：1003 在 y=2.5 切（预期下段 288 面 / 上段 132 面）、1002 在 y=2.9 按质心切；上段组成 `MirrorRig`，10°/s。
- 特效常量：主光束三层局部宽 `0.08 / 0.04 / 0.015 × 4.2 × 增粗`，屏幕最小 8 / 4 / 2 px；颜色 `#D8C0F0` α0.45 / `#E8D0FF` α0.85 / `#FBE5FF` α1.0；支援光束 `#C8A0F0`；开火总时长 0.5 s（0.08 充能 / 0.27 主光束 / 0.15 收束）；冲击光波 0.35 s 由 0.2 格扩到 1.5 格；散射光束宽=主光束 30%、0.12 s 淡出。
- cfg：`Defense.PrismTowerEnabled`、`Defense.PrismForwardingEnabled`，默认 true。
- 光棱塔**不进**经验名单（`DeviceXpMath.IsTrackedDevice` 不改）；`DeviceXpRuntime.cs`、`CoilLink.cs`、`DeviceRepairRule.cs` 不改。
- 共享源码（`ModShared/`）用块级 `namespace`（Unity 侧 C# 9），新增文件登记 csproj `<Compile Include>` 与 `selftest.ps1` 同步清单两处。
- 注入 MonoBehaviour 双构造器（`IntPtr` + 无参）、`Update` public、内部 try/catch 限次 trace 不关组件。
- 世界坐标 ribbon / 圆环挂场景根，不挂模型下；先 `DeviceModel.Finalize` 再挂特效。
- 新增文件 ≤ 300 行（辅助模块）/ ≤ 500 行（模块）。
- 编译：`E:\Game\Mod\survivallog-mods\sdk\dotnet\dotnet.exe`（不在 PATH）。Unity 只经 `build.ps1` / `selftest.ps1` 调用（不直接 `&` 调 Unity）。下载的 zip 是不可信文件：解压到独立目录，不在其中跑脚本，读它的 Python 一律 `-I`。
- 提交格式 `<type>：<描述>`（中文冒号）。工作区现有作者未提交的悬停角标改动（`EndlessGuardPlugin.cs`、`TeslaCoil.cs`、`TeslaCoilModel.cs` 等 7 文件 + `EGHoverBadge.cs`）：只追加不回退；这三个文件本计划**不 `git add`**，由作者处理。署名已在三处 README 加好，不再动。

## Review Focus

1. **非光棱塔设备开火经过新补丁**（电锯 / 箭塔 / 线圈 / 官方四件套）：必须零副作用——不读锁表、不改 `Attack`、不扫候选。→ Task 3 Step 2 首行早退；Task 8 实机第 7 步回归。
2. **`FireDevice` 原方法抛异常**：Harmony 不跑 postfix，若还原写在 postfix 里 `Attack` 永久残留。→ Task 3 Step 4 还原放 **Finalizer**；Task 3 Step 6 逐路径自查。
3. **主目标死于主命中**：扩散仍以它死前的位置为圆心。→ Task 3 Step 2 在 **prefix** 快照主目标位；Task 8 实机第 6 步看光波落点。
4. **边界值**：支援距离恰 7.0、扩散恰 1.5 格、同层恰 1.5 m 都算命中。→ Task 1 `InSupportRange_InclusiveAtBoundary` / `InDiffusionRange_InclusiveAtBoundary`。
5. **开关运行中关闭**：`PrismForwardingEnabled=false` 后下一发起 N=0、无锁定、无扩散；总开关关时补丁整体早退。→ Task 3 Step 2 两个门；Task 8 实机第 6 步末项。

---

### Task 1: PrismForwardMath 纯数值内核

**Files:**
- Create: `SurvivalLog.EndlessGuard/PrismForwardMath.cs`
- Create: `SurvivalLog.EndlessGuard.Tests/PrismForwardMathTests.cs`
- Modify: `SurvivalLog.EndlessGuard.Tests/SurvivalLog.EndlessGuard.Tests.csproj`（加 `<Compile Include="../SurvivalLog.EndlessGuard/PrismForwardMath.cs" />`）

**Interfaces:**
- Produces（`internal static class`，纯 BCL，零 Unity / interop 引用）：
  ```csharp
  internal const int MaxSupport = 8;
  internal const float SupportBonus = 1.5f, DiffusionRatio = 0.4f, DiffusionRadius = 1.5f, FloorTolerance = 1.5f, ThickStep = 0.15f;
  internal const int DiffusionMinSupport = 2;
  internal static int ClampSupport(int n);                                        // 夹到 0..MaxSupport
  internal static int BoostedAttack(int baseAttack, int supportCount);            // base<=0 原样；否则 Round(base×(1+1.5N))
  internal static int DiffusionDamage(int boostedAttack, int supportCount);       // N<2 → 0；否则 Round(boosted×0.4)
  internal static float BeamScale(int supportCount);                              // 1+0.15N
  internal static bool InSupportRange(float dx, float dy, float dz, float range); // |dy|<=FloorTolerance && dx²+dz²<=range²
  internal static bool InDiffusionRange(float dx, float dy, float dz);            // 同上，range=DiffusionRadius
  internal static List<int> PickSupporters(int count, Func<int,bool> eligible, Func<int,float> distSq); // 升序、封顶 8、同距按下标
  ```

- [ ] **Step 1: 写失败测试**（断言值 = Global Constraints 定值）

  ```csharp
  [Theory] [InlineData(40,0,40)] [InlineData(40,1,100)] [InlineData(40,2,160)] [InlineData(40,3,220)]
  [InlineData(40,4,280)] [InlineData(40,5,340)] [InlineData(40,6,400)] [InlineData(40,7,460)]
  [InlineData(40,8,520)] [InlineData(40,9,520)] [InlineData(0,5,0)] [InlineData(-10,5,-10)] [InlineData(7,1,18)]
  public void BoostedAttack_IsSpecTable(int b, int n, int expected) => Assert.Equal(expected, PrismForwardMath.BoostedAttack(b, n));

  [Theory] [InlineData(40,0,0)] [InlineData(100,1,0)] [InlineData(160,2,64)] [InlineData(220,3,88)]
  [InlineData(280,4,112)] [InlineData(520,8,208)] [InlineData(7,2,3)] [InlineData(5,2,2)]
  public void DiffusionDamage_OnlyWhenTwoOrMoreSupporters(int boosted, int n, int expected) => Assert.Equal(expected, PrismForwardMath.DiffusionDamage(boosted, n));

  [Theory] [InlineData(0,1.0f)] [InlineData(1,1.15f)] [InlineData(3,1.45f)] [InlineData(8,2.2f)] [InlineData(9,2.2f)]
  public void BeamScale_IsLinearCapped(int n, float expected) => Assert.Equal(expected, PrismForwardMath.BeamScale(n), 3);

  [Theory] [InlineData(-1,0)] [InlineData(0,0)] [InlineData(8,8)] [InlineData(9,8)]
  public void ClampSupport_ZeroToEight(int n, int expected) => Assert.Equal(expected, PrismForwardMath.ClampSupport(n));

  [Fact] public void InSupportRange_InclusiveAtBoundary()
  {   // 恰 7.0 含、7.01 不含；dy 恰 1.5 含、−1.51 不含；3-4-5=5 含、5-5≈7.07 不含
      Assert.True(PrismForwardMath.InSupportRange(7f, 0f, 0f, 7f));   Assert.False(PrismForwardMath.InSupportRange(7.01f, 0f, 0f, 7f));
      Assert.True(PrismForwardMath.InSupportRange(0f, 1.5f, 0f, 7f)); Assert.False(PrismForwardMath.InSupportRange(0f, -1.51f, 0f, 7f));
      Assert.True(PrismForwardMath.InSupportRange(3f, 0f, 4f, 7f));   Assert.False(PrismForwardMath.InSupportRange(5f, 0f, 5f, 7f));
  }

  [Fact] public void InDiffusionRange_InclusiveAtBoundary()
  {
      Assert.True(PrismForwardMath.InDiffusionRange(1.5f, 0f, 0f));  Assert.False(PrismForwardMath.InDiffusionRange(1.51f, 0f, 0f));
      Assert.True(PrismForwardMath.InDiffusionRange(0f, 1.5f, 0f));  Assert.False(PrismForwardMath.InDiffusionRange(0f, 1.51f, 0f));
      Assert.True(PrismForwardMath.InDiffusionRange(0f, 0f, 0f));
  }

  [Fact] public void PickSupporters_SortsByDistance_ExcludesIneligible_CapsAtEight()
  {   // 12 个候选，距离 = 12−i；i==3 锁定不可用；结果 = 最近 8 个且不含 3
      var r = PrismForwardMath.PickSupporters(12, i => i != 3, i => 12 - i);
      Assert.Equal(new[] { 11, 10, 9, 8, 7, 6, 5, 4 }, r);
  }

  [Fact] public void PickSupporters_TiesKeepLowerIndexFirst()
  {   // 0 与 2 同距(0)，1 与 3 同距(1)
      var r = PrismForwardMath.PickSupporters(4, _ => true, i => i % 2);
      Assert.Equal(new[] { 0, 2, 1, 3 }, r);
  }
  ```

- [ ] **Step 2: 跑测试确认失败**

  Run: `E:\Game\Mod\survivallog-mods\sdk\dotnet\dotnet.exe test SurvivalLog.EndlessGuard.Tests/SurvivalLog.EndlessGuard.Tests.csproj --filter "FullyQualifiedName~PrismForwardMath" --nologo`
  Expected: 编译错误 `PrismForwardMath` 未定义。

- [ ] **Step 3: 实现 `PrismForwardMath`**（签名见 Interfaces；`PickSupporters` = `Enumerable.Range(0,count).Where(eligible).OrderBy(distSq).Take(MaxSupport).ToList()`，`OrderBy` 稳定排序保证同距按下标）

- [ ] **Step 4: 跑测试确认通过**

  Run: 同 Step 2。Expected: `失败: 0，通过: 34`（13+8+5+4+1+1+1+1）。

- [ ] **Step 5: 提交** `git add SurvivalLog.EndlessGuard/PrismForwardMath.cs SurvivalLog.EndlessGuard.Tests/` → `feat：光棱塔合束与扩散纯数值内核`

---

### Task 2: PrismTower 四表注入 + cfg + 设备总表登记

**Files:**
- Create: `SurvivalLog.EndlessGuard/PrismTower.cs`（照 `TeslaCoil.cs` 逐段改）
- Modify: `SurvivalLog.EndlessGuard/ModDevices.cs:39`（`All`）
- Modify: `SurvivalLog.EndlessGuard/EndlessGuardPlugin.cs`（cfg ×2、`GuardTicker.Update`、`FastInjectTicker.Update`、loaded trace）

**Interfaces:**
- Produces:
  ```csharp
  internal static class PrismTower
  {
      internal const int Id = 99007;
      internal const int BaseAttack = 40;
      internal const string ResName = "P_PrismTower";
      internal static readonly int[] Materials = { 20004, 20004, 20004, 20005, 20002, 20002, 20002, 20002 };
      internal static bool TryInjectFast();
      internal static void OnStep();
  }
  internal static readonly Def Prism = new Def(PrismTower.Id, "eg_prism_tower.png", biteByAll: true);   // ModDevices
  internal static ConfigEntry<bool> PrismTowerEnabled, PrismForwardingEnabled;                            // EndlessGuardPlugin
  ```

- [ ] **Step 1: 写 `PrismTower.cs`**——复制 `TeslaCoil.cs` 改：`Id` / `ResName` / 名称「光棱塔」「光棱塔包裹」/ `Des`「盟军光棱塔，向范围内目标发射直线光束。7 格内其他光棱塔自动支援合束，支援塔越多伤害越高。」/ `ItemDes2`「拆封后可安装到防御位的光棱塔」/ 塔数值与家具数值按 Global Constraints / `Materials` / `LifeMin=120` / `defense_exp=35` / 图标常量指向 `eg_prism_tower.png` / `Lv4AppendText`「\n新增：解锁 光棱塔」/ trace 前缀 `[Prism]` / `_iconWeb = ModDevices.EnsureIcon(ModDevices.Prism)`。`SentinelsGreen` 同款五 dict 哨兵。

- [ ] **Step 2: `ModDevices.cs`**：加 `internal static readonly Def Prism = …;`，`All = { Arrow, Coil, Prism }`。

- [ ] **Step 3: `EndlessGuardPlugin.cs`**：
  - 字段 `internal static ConfigEntry<bool> PrismTowerEnabled, PrismForwardingEnabled;`
  - `Load()` 的 `CoilLinkEnabled` 之后 bind：
    `PrismTowerEnabled = Config.Bind("Defense", "PrismTowerEnabled", true, "注入新设备「光棱塔」：工作台配方（铁皮×3+木片+碎玻璃×4）+ 防线 Lv4 解锁 + 四表数值行（ID 99007，模型走 assetbundle）。false=停止注入；重启后干净。");`
    `PrismForwardingEnabled = Config.Bind("Defense", "PrismForwardingEnabled", true, "光棱塔支援合束：7 格内其他光棱塔向开火塔射支援光束，每座 +150% 基础伤害（最多 8 座），支援塔锁定 1.8 s 不开火；支援 ≥2 座时命中点 1.5 格内其他丧尸各受总伤害 40%。false=每发按单塔结算。");`
  - loaded trace 追加 `",prism=" + PrismTowerEnabled.Value + ",fwd=" + PrismForwardingEnabled.Value`
  - `GuardTicker.Update`：`TeslaCoil.OnStep` 之后 `try { PrismTower.OnStep(); } catch (Exception e) { EndlessGuardPlugin.Trace("ticker Prism: " + e.Message); }`
  - `FastInjectTicker.Update`：`TeslaCoil.TryInjectFast` 之后 `try { PrismTower.TryInjectFast(); } catch (Exception e) { EndlessGuardPlugin.Trace("[Prism] fast-inject: " + e.Message); }`

- [ ] **Step 4: 编译**

  Run: `E:\Game\Mod\survivallog-mods\sdk\dotnet\dotnet.exe build SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj -c Release --nologo`
  Expected: `0 个错误`。（`eg_prism_tower.png` 要到 Task 7 才内嵌，此前运行时走木板占位并落 trace，正常。）

- [ ] **Step 5: 自查**——读 `InjectTower` / `InjectFurniture` / `InjectRecipe`，与 Global Constraints 的 15 个数值逐项对照；`grep -c 99006 SurvivalLog.EndlessGuard/PrismTower.cs` 输出 `0`（无线圈 ID 残留）。

- [ ] **Step 6: 提交** `git add SurvivalLog.EndlessGuard/PrismTower.cs SurvivalLog.EndlessGuard/ModDevices.cs` → `feat：光棱塔四表注入与开关`

---

### Task 3: PrismForward 开火补丁（合束 / 锁定 / 扩散 / 事件）

**Files:**
- Create: `SurvivalLog.EndlessGuard/PrismForward.cs`
- Modify: `SurvivalLog.EndlessGuard/TeslaCoilFx.cs:253,292`（`BodyHeightOf`、`GetComp<T>` 由 `private static` 改 `internal static`）

**Interfaces:**
- Consumes: `PrismForwardMath`（Task 1）、`PrismTower.Id`（Task 2）、`EndlessGuardPlugin.Enabled / PrismTowerEnabled / PrismForwardingEnabled`、`TeslaCoilFx.BodyHeightOf(long, Vector3) → float`、`TeslaCoilFx.GetComp<T>(BaseAgent) → T`、`DeviceXpMath.BaseCfgOf`。
- Produces:
  ```csharp
  internal sealed class PrismFireEvent                 // 回收对象：处理器不得持有引用，当帧读完
  {
      internal long MainId;                            // 主塔家具 InstanceId
      internal Vector3 Target;                         // 主目标躯干中心（prefix 快照）；NaN = 未解析到
      internal int SupportCount, TotalDamage;          // TotalDamage = boosted（不含天赋）
      internal readonly List<long> SupporterIds = new();
      internal readonly List<Vector3> SupporterOrigins = new();   // 各支援塔逻辑位（贴地）
      internal readonly List<Vector3> DiffusionTargets = new();   // 各扩散目标躯干中心
  }
  internal static class PrismForward
  {
      internal static event Action<PrismFireEvent> PrismFired;
      internal static bool IsLocked(long furnitureInstanceId);
  }
  ```
  `PrismFirePatch`：`PrismForward` 的嵌套类，`[HarmonyPatch]`，`TargetMethod` = `AccessTools.Method(typeof(TowerCombatManager), "FireDevice", new[]{ typeof(Furniture), typeof(TowerDeviceComponent), typeof(Il2CppSystem.Collections.Generic.IReadOnlyList<long>) })`。
  - `static bool Prefix(Furniture furniture, TowerDeviceComponent device, Il2CppSystem.Collections.Generic.IReadOnlyList<long> aliveIds)`
  - `static void Postfix(Furniture furniture, TowerDeviceComponent device)`
  - `static Exception Finalizer(Furniture furniture, TowerDeviceComponent device, Exception __exception)` —— 返回 `__exception`

- [ ] **Step 1: 反汇编核对计时器复位位置**——用 `suite/tools/disasm_tool` 读 `TowerCombatManager.TickDevices`（RVA 从 `dump.cs` 取）：`AttackTimerSeconds`（+0x7C）的复位在调用 `FireDevice` 之前还是之后。结论写成一行注释放 `PrismFirePatch` 类头（"支援塔被跳过后：丢一发 / 锁定结束立刻补发"二选一）。两种都接受，只记实。

- [ ] **Step 2: 写 `Prefix`**，顺序固定：
  1. `furniture == null || DeviceXpMath.BaseCfgOf(furniture.AgentConfigId) != PrismTower.Id` → `return true`（Review Focus 1）。
  2. `Enabled` 关 或 `PrismTowerEnabled` 关 → `return true`。
  3. `IsLocked(furniture.InstanceId)` → 限流 trace `[Prism] skip locked id=` → `return false`。
  4. `PrismForwardingEnabled` 关 → `return true`（不写 `Attack`、不扫候选、不锁）。
  5. 枚举在场光棱塔（照 `CoilLink.CoilsInPlay` 写一份按 `PrismTower.Id` 过滤的 `PrismsInPlay`）；对每台取 `GetComp<TransformComponent>(f).Position`；排除自身与 `IsLocked` 者；`InSupportRange` + `PickSupporters` 选出支援塔（`range` 读 `ConfigManager.FindTowerDevice(PrismTower.Id).AttackRange`，读不到退 7）。
  6. **快照主目标位**（Review Focus 3）：`aliveIds[0]` → `GetAgent` → `TransformComponent.Position` + `BodyHeightOf`，写进 `_ev.Target`；解析失败写 `float.NaN`。
  7. 组装 `_ev`（`MainId`、`SupporterIds`、`SupporterOrigins`、`SupportCount`、`TotalDamage = BoostedAttack(device.Attack, N)`）；记 `_baseAttack = device.Attack`、`_pending = true`；最后一句 `device.Attack = _ev.TotalDamage`（写之前不得再有可抛异常的语句）。
  8. 给每座支援塔写锁：`_locks[id] = Time.time + 该塔 TowerDeviceComponent.AttackIntervalSeconds`（读不到退 1.8）；表超 256 条清空。用缩放时间：暂停不消耗锁定。

- [ ] **Step 3: 写 `Postfix`**（原方法正常返回时才跑）：
  1. `!_pending || _ev.MainId != furniture.InstanceId` → `return`。
  2. 扩散（`SupportCount >= DiffusionMinSupport` 且 `Target` 非 NaN）：`GetAllAgent()` → `Zombie` 且 `!IsDead` 且 `InstanceId != 主目标 id`；逻辑位 + `BodyHeightOf`；`InDiffusionRange` 命中者 `z.TakeHpDamage(DiffusionDamage(TotalDamage, N))`，位置追加进 `DiffusionTargets`；单只异常 catch 后继续。
  3. `PrismFired?.Invoke(_ev)`（catch 落 trace `[Prism] PrismFired 消费者异常:`）。
  4. 限流 trace（前 6 发）：`[Prism] fire N=<N> atk <base>→<boosted> sup=<ids 逗号> diff=<count>`。

- [ ] **Step 4: 写 `Finalizer`**（Review Focus 2）：`if (_pending && device != null) device.Attack = _baseAttack; _pending = false; return __exception;`

- [ ] **Step 5: 编译**

  Run: `E:\Game\Mod\survivallog-mods\sdk\dotnet\dotnet.exe build SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj -c Release --nologo`
  Expected: `0 个错误`。行为验证在 Task 8 实机（IL2CPP 运行时，单测不覆盖）。

- [ ] **Step 6: 逐路径自查**（读代码，列四种情况各对应哪几行）：①正常开火 ②锁定跳过（prefix 返 false：原方法不跑，postfix/finalizer 都见 `_pending=false`）③原方法抛异常（postfix 不跑，finalizer 还原）④prefix 在第 7 步写 `Attack` 之后抛（此时已无法进入 finally——确认第 7 步写 `Attack` 是最后一句）。类头注释记：**不挂 `[HarmonyBefore]` / `[HarmonyPriority]`**——光棱塔不在经验名单，`FireDevicePatch.Postfix` 读到的 `Attack` 只影响被 `Award` 丢弃的 xp；`DeviceFired` 由 `ArrowTowerFx` 按家具 id 查表忽略；无论两个 prefix 谁先，锁定跳过时另一个 prefix 的状态都无害。

- [ ] **Step 7: 提交** `git add SurvivalLog.EndlessGuard/PrismForward.cs SurvivalLog.EndlessGuard/TeslaCoilFx.cs` → `feat：光棱塔支援合束与扩散开火补丁`

---

### Task 4: 共享特效源码 PrismFxGeo / PrismFxRig / PrismFxPainter

**Files:**
- Create: `ModShared/PrismFxGeo.cs`、`ModShared/PrismFxRig.cs`、`ModShared/PrismFxPainter.cs`
- Modify: `ModShared/TeslaFxRig.cs:190`（`private static float PixelSize` → `internal static`）
- Modify: `SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj`（`TeslaFxPainter.cs` 之后加三行 `<Compile Include="../ModShared/PrismFx*.cs" />`）
- Modify: `_tools/EGAssets/selftest.ps1`：同步清单加 `"PrismFxGeo.cs", "PrismFxRig.cs", "PrismFxPainter.cs"`；首行改 `param([string]$Unity = "", [string]$Method = "EGAssets.EGTeslaCoil.FxSelfTest")`，`-executeMethod` 用 `$Method`

**Interfaces:**
- Consumes: `TeslaFxGeo.Ribbon(Mesh, List<Vector3>, Vector3 camPos, float wStart, float wEnd)`、`TeslaFxRig.ActiveCamera()` / `CamPos()` / `PixelSize(Vector3)`、`TeslaFxMeshes.Disc(int rings, int seg)`。
- Produces（`public`，块级 `namespace SurvivalLog.ModShared`）：
  ```csharp
  public static class PrismFxGeo
  {
      public const float MirrorY = 3.65f;   // 镜组中心（prefab 局部；Task 5 DumpParts 后校准）
      public const float EmitY = 3.95f;     // 光束出射点
      public const float PillarY0 = 1.05f, PillarY1 = 1.70f;
      public static List<Vector3> Line(Vector3 a, Vector3 b, int seg);                     // 直线细分，seg+1 点
      public static List<Vector3> Jitter(List<Vector3> pts, System.Random rng, float amp);  // 横向微抖，幅度 ≤ amp
      public static Mesh Ring(int rings, int seg, float innerRatio);                        // 顶点色 alpha 内 1 → 外 0
  }
  public sealed class PrismFxRig
  {
      public PrismFxRig(Transform model, Material core, Material glow, Material ring);   // Mid = glow 克隆改色 #E8D0FF α0.85
      public Elem NewElem(string name);                     // 三层 ribbon：Glow / Mid / Core（各持材质克隆）
      public MeshRenderer NewDisc(string name, Mesh mesh);  // Disc 网格 + core 材质克隆，默认隐藏
      public MeshRenderer NewRing(string name, Mesh mesh);  // ring 材质克隆，默认隐藏
      public IReadOnlyList<Material> Glass { get; }         // 模型下 PillarGlass / MirrorGlass 的材质副本（呼吸用）
      public float Width(float local, float minPx);         // max(local×lossyScale.y, minPx×PixelSize(MirrorY 处))
      public Vector3 Emit();                                // 模型局部 (0, EmitY, 0) 的世界坐标
      public void Dispose();
      public sealed class Elem { public MeshFilter Glow, Mid, Core; public void Clear(); }
  }
  public sealed class PrismFxPainter
  {
      public PrismFxPainter(Transform model, Material core, Material glow, Material ring);
      public void Breathe(float t, float alert);            // 玻璃材质 _BaseColor 亮度 1 + 0.2×sin(2π t/2)×(1+0.5×alert)
      public void DrawFire(Vector3 emitWorld, Vector3 target, IList<Vector3> supportFrom, int supportCount, IList<Vector3> diffusionTargets, float phase, float t);
      public void Hide();
      public void Dispose();
  }
  ```
  `DrawFire.phase` = 0..1（0.5 s 归一）：< 0.16 充能（竖直细光束自底座升到出射点 + 塔顶闪白 0.12 m）；0.16~0.70 主光束（三层直线，`Jitter` 幅度 = 1 px 对应世界尺寸）+ 每条支援光束（`supportFrom[i]` 的镜组高度 → `emitWorld`）+ 命中闪白 0.35 m；`supportCount ≥ 2` 时自 phase 0.16 起冲击光波（0.35 s 内半径 0.2→1.5 格，圆心 `target`，面向相机）与散射光束（`target` → `diffusionTargets[i]` 躯干中心）；> 0.70 收束。宽度：辉光 `0.08×4.2×BeamScale(N)`、中带 `0.04×4.2×BeamScale`、核心 `0.015×4.2×BeamScale`，各经 `Rig.Width(local, 8/4/2)`；支援光束宽 = 核心宽、散射光束宽 = 核心宽 × 0.3。

- [ ] **Step 1: 实现 `PrismFxGeo`**（`Ring` 照 `TeslaFxMeshes.Disc` 结构，从 `innerRatio` 起、alpha 线性到外圈 0；`Jitter` 只动垂直于光束的两个横向）

- [ ] **Step 2: 实现 `PrismFxRig`**（场景根 + 材质克隆 + 元素工厂，照 `TeslaFxRig` 去掉线圈专用字段；`Glass` 按**节点名** `PillarGlass` / `MirrorGlass` 找 Renderer 并克隆其 `sharedMaterial` 回写，`Dispose` 时销毁副本）

- [ ] **Step 3: 实现 `PrismFxPainter`**（元素：主光束 ×1、支援光束 ×8 池、散射光束 ×8 池、竖直充能光束 ×1、塔顶闪白盘 ×1、命中闪白盘 ×1、冲击光波 ×1；全部默认隐藏；`Hide()` 清网格并隐藏盘 / 环）

- [ ] **Step 4: 登记两处**（csproj、selftest.ps1）

- [ ] **Step 5: 编译两处**

  Run: `E:\Game\Mod\survivallog-mods\sdk\dotnet\dotnet.exe build SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj -c Release --nologo` → `0 个错误`
  Run: `powershell -NoProfile -ExecutionPolicy Bypass -File _tools\EGAssets\selftest.ps1` → `unity exit=0`、`[FxSelfTest] PASS`（Unity 侧编译通过；本任务不改 TeslaFx 任何行为，线圈自测照过即可）

- [ ] **Step 6: 提交** `git add ModShared/PrismFxGeo.cs ModShared/PrismFxRig.cs ModShared/PrismFxPainter.cs ModShared/TeslaFxRig.cs SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj _tools/EGAssets/selftest.ps1` → `feat：光棱塔特效共享源码（直线光束、圆环、台架、绘制器）`

---

### Task 5: Unity 工程——导入模型、切分镜组、打包 bundle

**Files:**
- Create（解压产物）：`_tools/EGAssets/Assets/PrismTowerExternal/model.dae` + `textures/`（只放 7 张：`01___Default_1001_{albedo,normal,AO}`、`01___Default_1002_{albedo,normal,AO}`、`01___Default_1003_albedo`）
- Modify: `.gitignore`
- Create: `_tools/EGAssets/Assets/Editor/EGPrismTower.cs`、`EGPrismTowerBundle.cs`（含 `EGPrismMaterials`）、`EGMeshSplit.cs`、`EGPrismTowerParts.cs`
- Create（生成物，入库）：`_tools/EGAssets/Assets/PrismTowerBundle/`（prefab + 6 材质 + 4 网格）；（生成物，不入库）`_tools/EGAssets/BundleOutput/endlessguard_prism`

**Interfaces:**
- Produces（Unity 侧，C# 9）：
  ```csharp
  namespace EGAssets {
  public static class EGPrismTower { public static void BuildBundle(); public static void BuildIcon(); public static void DumpParts(); public static void FxSelfTest(); }
  internal static class EGMeshSplit { internal static Mesh[] SplitByY(Mesh src, Matrix4x4 toRoot, float y, string lowerName, string upperName); } // [lower, upper]，顶点烘焙到 root 空间，非索引，保留 normal / tangent / uv
  internal static class EGPrismMaterials { internal static void Apply(GameObject model); }   // 图标与自测共用：克隆 URP Lit 绑 AssetDatabase 贴图
  }
  ```
  prefab 结构（`Assets/PrismTowerBundle/PrismTowerExt.prefab`，根在原点、高 4.2）：
  ```
  PrismTowerExt
  ├─ Body          (1001)                 → EXT_Body.mat
  ├─ HeadLower     (1002 下段)            → EXT_Head.mat
  ├─ PillarGlass   (1003 下段)            → EXT_Glass.mat
  └─ MirrorRig     (空节点，根下，局部位姿 identity)
     ├─ MirrorFrame  (1002 上段)          → EXT_Head.mat
     └─ MirrorGlass  (1003 上段)          → EXT_Glass.mat
  ```
  运行时与自测按**节点名**定角色。材质：`EXT_Body` / `EXT_Head` / `EXT_Glass`（占位）/ `Fx_PrismCore`（EG/BoltRibbon，`#FBE5FF`）/ `Fx_PrismGlow`（EG/BoltRibbon，`#D8C0F0` α0.45）/ `Fx_PrismRing`（EG/UnlitAdditive，`#D8C0F0`）。bundle 内资产路径：`Assets/PrismTowerExternal/textures/01___Default_1001_albedo.jpg` 等 7 个、`Assets/PrismTowerBundle/Fx_PrismCore.mat` 等 3 个、`Assets/PrismTowerBundle/PrismTowerExt.prefab`。

- [ ] **Step 1: 解压**——`python -I` 读 `D:\Downloads\red-alert-2-allied-prism-tower.zip` 的 `source/model.zip`，从中取 `model/model.dae` 与 `model/textures/` 里的 7 张，写到 `PrismTowerExternal/`（`model.dae` 在根、7 张在 `textures/`）。不在该目录内执行任何脚本。

- [ ] **Step 2: `.gitignore` 加一行** `_tools/EGAssets/Assets/PrismTowerExternal/textures/`，注释：`# 光棱塔原始贴图不入库；来源 Sketchfab「Red Alert 2 - Allied Prism tower」（CC BY 4.0，Ska-Ara），重打 bundle 前需放回`

- [ ] **Step 3: 写 `EGMeshSplit.SplitByY`**——遍历 `src` 全部子网格三角形，质心经 `toRoot` 变换后 `y ≥ 阈值` 入 upper；输出非索引网格（position / normal（逆转置）/ tangent / uv0）；每侧顶点数 = 三角形数 × 3。

- [ ] **Step 4: 写 `EGPrismTowerBundle.Build`**（照 `TeslaCoilBundle.Build`）：
  1. `ConfigureTextures`：albedo / normal 1024、AO 512，normal 设 `NormalMap`，Clamp。
  2. 建 3 个占位材质 + 3 个 Fx 材质（`Shader.Find("EG/BoltRibbon")` / `"EG/UnlitAdditive"` 缺失抛异常）。
  3. 载入 `model.dae` 实例化到 `PrismTowerExt` 根下，`CalcBounds` → 均匀缩放到高 **4.20**、xz 居中、min y 归 0。
  4. **按材质名定角色并改名**：遍历子 Renderer，`sharedMaterial.name` 含 `1001`→`Body`、`1002`→`Head`、`1003`→`Glass`；任一角色缺失抛异常并打出实际材质名清单。
  5. 切分：`Head` → `SplitByY(mesh, child.localToWorldMatrix（相对根）, 2.90f, "HeadLower", "MirrorFrame")`；`Glass` → 阈值 **2.50f**，`"PillarGlass"` / `"MirrorGlass"`。四个新 Mesh 存 `PrismTowerBundle/<名>.asset`；删原 `Head` / `Glass`；建 `MirrorRig`（根下、identity）挂 `MirrorFrame`、`MirrorGlass`；四个新节点局部变换 identity。
  6. **断言**：`PillarGlass` 三角形数 == 288、`MirrorGlass` == 132；不符抛异常并打出实际数（导入结果与 dae 解析不一致，停止，不带病打包）。
  7. 绑材质（玻璃关阴影）、存 prefab、`MarkBundle`（dae、7 贴图、4 网格、6 材质、prefab）、`BuildAssetBundles(ChunkBasedCompression, StandaloneWindows64)`。
  8. `Debug.Log("[EGAssets] bundle=" + path + " size=" + size)`；每个节点一行包围盒与三角形数。

- [ ] **Step 5: 写 `EGPrismMaterials.Apply`**（照 `EGCoilMaterials.Apply`：按节点名克隆 URP Lit 绑贴图；玻璃 `_Surface=1`、`_BaseColor.a=0.55`、`_ZWrite=0`、队列 3000、光滑 0.85、金属 0.2；其余金属 0.7 / 光滑 0.74）

- [ ] **Step 6: 写 `EGPrismTowerParts.Dump`**（照 `EGTeslaCoilParts.Dump`，prefab 路径改；半径分层 42 段 × 0.1 m）

- [ ] **Step 7: 写 `EGPrismTower.cs` 入口**（照 `EGTeslaCoil.cs`：`BuildBundle` / `BuildIcon`（`EGIcon.Render(prefab, EGPrismMaterials.Apply, <repo>/_candidates/prism-tower/icon/eg_prism_tower_src.png, 1024, 40f, 34f)`）/ `DumpParts` / `FxSelfTest`（Task 6 填，本步 `throw new Exception("Task 6")`）/ 私有 `Run(Action)`）

- [ ] **Step 8: 跑 DumpParts**

  Run: `powershell -NoProfile -ExecutionPolicy Bypass -File _tools\EGAssets\build.ps1 -Method EGAssets.EGPrismTower.DumpParts`
  Expected: `unity exit=0`；`_tools\EGAssets\build.log` 的 `[Parts]` 行：`Body` y 0~≈2.18、`HeadLower` ≈2.13~2.90、`MirrorFrame` 2.90~4.200、`PillarGlass` ≈1.05~1.70、`MirrorGlass` ≈3.15~4.14，`verts` 非零，无 `error CS`。把 `MirrorRig` 中心 y、镜片顶 y 与 `PrismFxGeo.MirrorY` / `EmitY`（3.65 / 3.95）对照，偏差 > 0.05 则改常量并重跑 Task 4 Step 5。

- [ ] **Step 9: 跑 BuildBundle**

  Run: `powershell -NoProfile -ExecutionPolicy Bypass -File _tools\EGAssets\build.ps1 -Method EGAssets.EGPrismTower.BuildBundle`
  Expected: `unity exit=0`；`[EGAssets] bundle=…endlessguard_prism size=<字节数>`（预期 3~6 MB）；`BundleOutput\endlessguard_prism` 存在。

- [ ] **Step 10: 提交** `git add .gitignore _tools/EGAssets/Assets/Editor/EGPrismTower.cs _tools/EGAssets/Assets/Editor/EGPrismTowerBundle.cs _tools/EGAssets/Assets/Editor/EGMeshSplit.cs _tools/EGAssets/Assets/Editor/EGPrismTowerParts.cs _tools/EGAssets/Assets/PrismTowerBundle/ _tools/EGAssets/Assets/PrismTowerExternal/model.dae _tools/EGAssets/Assets/PrismTowerExternal/model.dae.meta` → `build：光棱塔 AssetBundle 构建（Ska-Ara 模型，镜组切分旋转）`

---

### Task 6: 离线自测出图 + 审核图

**Files:**
- Create: `_tools/EGAssets/Assets/Editor/EGPrismSelfTest.cs`
- Create: `_tools/prism_review.py`
- Modify: `_tools/EGAssets/Assets/Editor/EGPrismTower.cs`（`FxSelfTest` 去占位 → `EGPrismSelfTest.Run`）

**Interfaces:**
- Consumes: `PrismFxPainter.DrawFire`（Task 4 签名）、`EGPrismMaterials.Apply`、相机常量同 `EGFxSelfTest`（3840×2160、Pitch 40°、Fov 43°、Dist 11.6 m）。
- Produces: `_candidates/prism-tower/review/{idle_01..06, fire_n0_1..8, fire_n3_1..8, shock_1..4, fire_n3_full}.png`（27 张）；`prism_review.py` 产出同目录 `compare_idle.png`、`compare_fire.png`、`idle.gif`、`fire_n3.gif`。

- [ ] **Step 1: 写 `EGPrismSelfTest.Run`**（照 `EGFxSelfTest.Run` 搭场景：地面 / 网格 / 太阳 / 标定相机）：
  - `AssertGeometry()`：`Ribbon` 顶点数 `n×8`、索引数 `(n−1)×36`；`Ring(4,32,0.72)` 顶点数 `1+4×32`、三角形数 `32×2 + 3×32×2`；`Line(a,b,16)` 17 点且首尾 = a / b；`Jitter` 不改首尾点。任一不符抛 `Exception`。
  - 主塔在原点（偏航 15°、缩放 0.50）；三座支援塔在 `(2.2,0,1.4)`、`(-2.6,0,0.8)`、`(0.8,0,-2.4)`（都在 7 格内，同缩放）。
  - 代理丧尸（脚位，躯干中心 = 脚位 + 0.9）：主目标 `(4.6,0,-0.6)`；扩散目标 `(5.3,0,0.3)`、`(3.9,0,0.2)`、`(4.9,0,-1.5)`；范围外 `(7.2,0,-0.4)`。
  - 相机：`rotation = Euler(40,0,0)`，`position = (0, MirrorY×0.5, 0) − forward×11.6`。
  - 出图：`idle_01..06`（每帧 `MirrorRig` 绕 Y 转 6°，`painter.Breathe(t, 0)`）；`fire_n0_1..8`（`DrawFire(主塔 Emit, 主目标, 空, 0, 空, i/8, t)`）；`fire_n3_1..8`（`supportFrom` = 三座支援塔的 `(x, MirrorY×0.5, z)`，`diffusionTargets` = 三个扩散目标）；`shock_1..4`（裁命中点近景）；`fire_n3_full`（整屏）。
  - 末尾 `Debug.Log("[FxSelfTest] PASS")`。

- [ ] **Step 2: 跑自测**

  Run: `powershell -NoProfile -ExecutionPolicy Bypass -File _tools\EGAssets\selftest.ps1 -Method EGAssets.EGPrismTower.FxSelfTest`
  Expected: `unity exit=0`、`[FxSelfTest] PASS`、27 张图。

- [ ] **Step 3: 写 `prism_review.py`**（`python -I` 运行，参数 `[ra2ref 目录]` 默认 `D:/temp/ra2ref`）——`compare_idle.png`：上排 RA2 `prism3.webp` 第 0/4/8 帧、下排 `idle_01/03/05`，按塔高等高对齐；`compare_fire.png`：`ares_prism.jpg` 左塔裁剪 vs `fire_n0_2`；`idle.gif`（20 Hz）、`fire_n3.gif`（25 Hz）。

- [ ] **Step 4: 自审**——打开 `compare_idle.png` / `compare_fire.png` / `fire_n3_2.png` / `shock_2.png`，逐项核对：镜组接缝无裂缝 / 重叠；光束直而不折、三层可辨；支援光束落在镜组高度；冲击光波半径与丧尸间距一致（1.5 格）；散射光束只指向三个扩散目标；范围外丧尸无光束。不达标改 Task 4 常量后重跑 Step 2~4，直到自己满意才进 Task 7。

- [ ] **Step 5: 提交** `git add _tools/EGAssets/Assets/Editor/EGPrismSelfTest.cs _tools/EGAssets/Assets/Editor/EGPrismTower.cs _tools/prism_review.py` → `test：光棱塔特效离线自测与审核图`

---

### Task 7: 运行时模型供应 + 特效组件 + 图标

**Files:**
- Create: `SurvivalLog.EndlessGuard/PrismTowerModel.cs`、`SurvivalLog.EndlessGuard/PrismTowerFx.cs`
- Create（生成物，入库）：`SurvivalLog.EndlessGuard/Resources/eg_prism_tower.png`
- Modify: `SurvivalLog.EndlessGuard/ArrowTowerModel.cs:287`（`SupplyCore` 分流）、`SurvivalLog.EndlessGuard/TeslaCoilModel.cs:215`（`FindLit` → `internal`）、`SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj`（`<EmbeddedResource Include="Resources\eg_prism_tower.png" />`）

**Interfaces:**
- Consumes: `PrismTower.ResName / Id`、`DeviceModel.Finalize`、`PrismForward.PrismFired` / `PrismFireEvent`（Task 3）、`PrismFxPainter`（Task 4）、`TeslaCoilModel.FindLit()`、`TeslaCoilFx.BodyHeightOf / GetComp`。
- Produces:
  ```csharp
  internal static class PrismTowerModel
  {
      private const float InstallScale = 0.50f;
      private static readonly DeviceModel.Shape PrismShape = new(new Vector3(2.0f, 4.2f, 2.0f), new Vector3(0f, 2.1f, 0f), 4.6f, 2.0f);
      internal static void Arm();
      internal static GameObject Supply(string path, GameObject root, bool worldStays, Vector3? localPos, Vector3? localEuler, Vector3? localScale);
      internal static void ApplyMaterials(GameObject inst, bool force);
  }
  internal sealed class PrismTowerFx : MonoBehaviour   // 双构造器；public Update
  {
      public void Init(AssetBundle bundle, GameObject model);
  }
  ```
  材质角色按节点名：`Body`→1001、`HeadLower` / `MirrorFrame`→1002（金属 0.7 / 光滑 0.74）、`PillarGlass` / `MirrorGlass`→1003（`_Surface=1`、`_BaseColor.a=0.55`、`_ZWrite=0`、队列 3000、光滑 0.85、金属 0.2）。bundle 内 Fx 材质路径：`Assets/PrismTowerBundle/Fx_PrismCore.mat`、`Fx_PrismGlow.mat`、`Fx_PrismRing.mat`。

- [ ] **Step 1: 写 `PrismTowerModel.cs`**（照 `TeslaCoilModel.cs` 现行写法，含退回菜单后资源回收自愈）：bundle 路径 `EndlessGuard/assets/endlessguard_prism`；实例名 `PrismTower`；`Finalize(inst, PrismShape, "prism", out _)` 后 `AttachFx`；trace 前缀 `[Prism]`；门 = `Enabled` + `PrismTowerEnabled`。

- [ ] **Step 2: `ArrowTowerModel.SupplyCore` 加分流**——`TeslaCoil.ResName` 分支之后：
  ```csharp
  if (path.IndexOf(PrismTower.ResName, StringComparison.Ordinal) >= 0)
  {
      var prism = PrismTowerModel.Supply(path, root, worldStays, localPos, localEuler, localScale);
      if (prism != null) return prism;
      return fallback;
  }
  ```

- [ ] **Step 3: 写 `PrismTowerFx.cs`**（照 `TeslaCoilFx`）：
  - `Init`：加载三个 Fx 材质（缺一落 `[PrismFx] FAIL 特效材质缺失` 返回）；建 painter；`_rig = model.transform.Find("MirrorRig")`；订阅 `PrismForward.PrismFired`；`Hide()`；trace `[PrismFx] init ok pos= scale=`。
  - `Update`（unscaled dt）：`_rig` 绕 Y 转 10°/s；`painter.Breathe(_t, _alert)`；每 0.3 s 扫射程内活丧尸（照 `TeslaCoilFx.Scan`，`alert` 平滑）定 `alert`；开火状态机 0.5 s：收到事件且 `IsOwnModel(e.MainId)` → 每帧 `DrawFire(_painter 自身 Emit, e.Target, e.SupporterOrigins, e.SupportCount, e.DiffusionTargets, _stateT/0.5f, _t)`，到时 `Hide()` 回待机。
  - `IsOwnModel` / `OwnLogicPos`：照 `TeslaCoilFx` 复制。
  - 异常限 5 条 trace，不关组件；`OnDestroy` 退订 + `Dispose`。

- [ ] **Step 4: 图标**——`powershell -NoProfile -ExecutionPolicy Bypass -File _tools\EGAssets\build.ps1 -Method EGAssets.EGPrismTower.BuildIcon` → `python -I _tools\make_icon.py _candidates\prism-tower\icon\eg_prism_tower_src.png SurvivalLog.EndlessGuard\Resources\eg_prism_tower.png 256` → csproj 加 EmbeddedResource。看图标：镜组在上、底座完整、无黑边。

- [ ] **Step 5: 编译**

  Run: `E:\Game\Mod\survivallog-mods\sdk\dotnet\dotnet.exe build SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj -c Release --nologo`
  Expected: `0 个错误`。

- [ ] **Step 6: 提交** `git add SurvivalLog.EndlessGuard/PrismTowerModel.cs SurvivalLog.EndlessGuard/PrismTowerFx.cs SurvivalLog.EndlessGuard/ArrowTowerModel.cs SurvivalLog.EndlessGuard/Resources/eg_prism_tower.png SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj` → `feat：光棱塔模型供应、特效组件与图标`

---

### Task 8: 部署、实机核对、文档、收尾

**Files:**
- Modify: `SurvivalLog.EndlessGuard/DESIGN.md`、`SurvivalLog.EndlessGuard/CHANGELOG.md`、`README.md`、`E:\Game\Mod\survivallog-mods\suite\tools\gamekb\moddeps.json`

**Interfaces:**
- Consumes: Task 1~7 全部产物。Produces: 部署到游戏的 dll + bundle；作者实机结论；文档三件 + moddeps。

- [ ] **Step 1: 全量验证**——`dotnet test SurvivalLog.EndlessGuard.Tests/SurvivalLog.EndlessGuard.Tests.csproj --nologo` 全部通过；`dotnet build … -c Release --nologo` `0 个错误`。

- [ ] **Step 2: 部署**（游戏关闭后；仓库无部署脚本，手动复制并核 MD5）：
  - `SurvivalLog.EndlessGuard\bin\Release\SurvivalLog.EndlessGuard.dll` → `E:\SteamLibrary\steamapps\common\Survival Log\BepInEx\plugins\`
  - `_tools\EGAssets\BundleOutput\endlessguard_prism` → `…\BepInEx\plugins\EndlessGuard\assets\`
  - 源与目标 `md5sum` 一致；删掉旧的 `BepInEx\EndlessGuard_trace.txt` 便于对账。

- [ ] **Step 3: 请作者启动游戏并进档**，实现方读 trace 对账：`[Prism] tables injected 99007 + defenseLv4 unlocked`、`[Device] icon file written: …eg_prism_tower.png`、`[Repair] hpPerUnit +N 条` 与 `[XP] biteRule +N 条` 各比上一局多 1 条。缺任一行即停，先修。

- [ ] **Step 4: 请作者造一台装上**，读 trace：`[Prism] model supplied #1 pos= scale=`、`[Prism] contract: ShowState=ok ModelAnimator=ok NavMeshObstacle=ok HeadBar/CenterPoint=ok`、`[PrismFx] init ok`。看游戏窗口截图：外观与 `compare_idle.png` 一致，镜组在转，高约 2.1 m，底座四脚与相邻设备无碍。

- [ ] **Step 5: 请作者逐项做「设备六件事」**：点选、悬停看耐久、修理、搬动与拆除、加藤蔓、被僵尸咬掉血；制作台看图标。任一失败回对应 Task 修（点不中→`Finalize` / 罩体；修不了→`DeviceRepairRule` 是否按 `ModDevices.All` 登记到 99007；不咬→`biteByAll`）。

- [ ] **Step 6: 请作者按 spec §10 第 2~7 步做战斗验证**，实现方对 trace：单塔 `fire N=0 atk 40→40`；两塔 `N=1 atk 40→100` 且支援塔 1.8 s 内只见 `skip locked`；三塔 `N=2 … diff=<k>`，范围内丧尸各掉 64、范围外不掉；拆主塔后 2 s 内支援塔出现 `fire` 行；`PrismForwardingEnabled=false` 后下一发 `N=0` 且无 `skip locked`。

- [ ] **Step 7: 回归**——`[Coil]`、`[Tower]`、`[XP]` 行与改前同形；电锯 / 箭塔 / 线圈 / 尖刺反伤 / 燃烧瓶伤害不变（作者观察）。

- [ ] **Step 8: 文档三件 + moddeps**——DESIGN：§1 加功能 8、§2.10 写原版证据（引 spec §2）+ 实现机制（引 spec §6）+ Task 3 Step 1 的计时器结论 + 实机日期结论、§3 表、§4 cfg、§8 挂点（`FireDevice` 多一个 `PrismFirePatch`；`Zombie.TakeHpDamage` 由 `PrismForward` 直调不挂）、§9 清单；CHANGELOG 未定号小节加「新增：光棱塔」一条（讲玩家能感知的：支援合束、扩散、增粗、两个开关）；README Configuration 段加两个开关；moddeps `apis` 追加 `"PrismForward 在 TowerCombatManager.FireDevice prefix 内临时改写组件 Attack、finalizer 还原（每发）；直调 Zombie.TakeHpDamage 结算扩散（不挂）"`。

- [ ] **Step 9: 收尾**——作者确认外观后删 `_candidates/prism-tower/`、`_tools/EGAssets/*.log`、`D:\temp\eg_prism_spec\gen.py`；`git status` 无过程产物；新增文件行数 ≤ 300 / 500。

- [ ] **Step 10: 提交** `git add SurvivalLog.EndlessGuard/DESIGN.md SurvivalLog.EndlessGuard/CHANGELOG.md README.md` → `docs：光棱塔设计记录、更新日志与开关说明`（moddeps 在 suite 仓，单独 `docs：EndlessGuard 光棱塔挂点备注`）

---

## Self-Review 记录

- **Spec 覆盖**：§3.1 数值→Task 2；§3.2~3.4 规则→Task 1（数学）+ Task 3（运行时）；§3.5 开关→Task 2 cfg + Task 3 门；§4 模型→Task 5 + Task 7；§5 特效→Task 4 + Task 6 + Task 7；§6.1~6.3→Task 2；§6.4~6.6→Task 3；§6.7→不改既有文件；§9 文档→Task 8；§10 验证→各 Task 步骤 + Task 8。
- **类型一致**：`PrismForwardMath` 签名 Task 1 / Task 3 一致；`PrismFireEvent` 字段 Task 3 / Task 7 一致；`DrawFire(emitWorld, target, supportFrom, supportCount, diffusionTargets, phase, t)` Task 4 / 6 / 7 一致；`PrismFxRig` 与 `PrismFxPainter` 构造同为 `(Transform, Material core, Material glow, Material ring)`。
- **Review Focus**：5 条各落到 Task 1 / Task 3 / Task 8 的具体步骤。
- **与 spec 的三处实现裁定差异**（已回写 spec §6.4 / §6.6 / §8）：还原走 Finalizer 而非 postfix finally；事件用 `PrismFireEvent` 载荷类而非 7 泛型 `Action`；支援光束由主塔统一绘制；新增 `PrismFxRig.cs`。
- **篇幅**：计划 ≈ spec 的 1.2 倍；代码块只有测试与签名。
