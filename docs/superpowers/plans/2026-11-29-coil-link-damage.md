# 磁暴线圈联动增伤 + 悬停 buff 显示 实施计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在场磁暴线圈按台数分档提高全部线圈的伤害，并在官方悬停弹窗里稳定显示一行联动 buff。

**Architecture:** 伤害侧是状态式：每 2 秒巡检一次在场台数，台数和开关决定目标档位；期望攻击力写进线圈配置行，组件值一律由官方 `TowerDeviceComponent.OnInit` 重读，mod 不直接写组件。显示侧在官方头条 `Obj_Name` 下挂一个克隆自 `Text_Name` 的自有文本节点，由"内容来源注册表"填充，两处 Harmony 后缀驱动，官方代码碰不到它。

**Tech Stack:** C# / .NET 6，BepInEx 6 IL2CPP，HarmonyX，Il2CppInterop；单测 xunit（纯数值内核按单文件链接）。

**Spec:** `docs/superpowers/specs/2026-11-29-coil-link-damage-design.md`

## Global Constraints

- 作者决议（spec §2）：不判范围，在场即算，封顶 5；档位 ×1.0 / 1.2 / 1.5 / 2.0 / 3.0；buff 生效时写一次、失效时还原；不碰官方伤害公式与扣血，`Zombie.TakeHpDamage` 保持只读、不挂。
- 组件值的唯一写入方是官方 `OnInit`；mod 只写配置行和自有 UI 节点。
- 不写存档，`AgentConfigId` 不变。不改 `DeviceXpRuntime.cs`，不改 `DeviceXpHover.cs`。
- 行数上限：新增工具类不超过 300 行。注释与命名沿用本仓风格，类头写明机制与实证地址。
- 实证基线为实机 11-26 构建 RVA：`FireDevice` 0x290BE40、`TowerDeviceComponent.OnInit` 0x30CC820、`BuffComponent.GetTalentEffectRatio` 0x30BBC00、`FurnitureHeadBar.ShowHp` 0x3040070、`FurnitureHeadBar.OnLogicUpdate` 0x303BD10、`FurnitureHeadBar.EnsureTagRow` 0x3038F40、`FurnitureHeadBar.NewTagRowText` 0x303B450。
- commit 仅在作者明确要求时创建，格式 `<type>：<描述>`（中文冒号）。未获授权时跳过所有 Commit 步骤，改动留在工作区。
- 只跑定向测试。全量 `dotnet test` 仅在 Task 4 做一次。
- 实机验证由作者执行（spec §8）。实现方不报"修好"，只交付构建、单测结果、trace 自证行和清单。

## Review Focus

1. 台数超过 5（含极大值）：必须封顶 5 档、不越界。Task 1 的 `TierOf_ClampsToOneToFive`、`MultiplierFor_IsSpecTable`、`BoostedAttack_RoundsAwayFromZero`、`BuffLine_IsSpecText`。
2. 开关关闭时档位已生效：下一步必须按 1 档还原，不能残留。Task 1 的 `TargetTier_DisabledForcesOne`；实机清单第 7 步。
3. 世界未就绪或读档半程，台数读到 0：不崩、不产生 buff。Task 1 的 `TargetTier_DisabledForcesOne`（0→1）与 `BuffLine_IsSpecText`（0→空）；Task 2 Step 3 第 1 条的就绪门。
4. 基础攻击为 0 或负数：原样返回，不做乘法。Task 1 的 `BoostedAttack_RoundsAwayFromZero`。
5. 悬停着一台线圈时第二台落地，内容由空变非空：联动行必须出现，不能因为"节点未建"而永不创建。依赖 il2cpp 类型，无单测；由 Task 3 Step 3 的 Push 分支落实，实机清单第 3、5 步覆盖。

---

### Task 1: CoilLinkMath 纯数值内核

**Files:**
- Create: `SurvivalLog.EndlessGuard/CoilLinkMath.cs`
- Create: `SurvivalLog.EndlessGuard.Tests/CoilLinkMathTests.cs`
- Modify: `SurvivalLog.EndlessGuard.Tests/SurvivalLog.EndlessGuard.Tests.csproj`（`<Compile Include>` 列表）

**Interfaces:**
- Produces（命名空间 `SurvivalLog.EndlessGuard`，`internal static class CoilLinkMath`，零游戏依赖）:
  - `const int MaxCount = 5`
  - `readonly float[] Multipliers = { 1.0f, 1.2f, 1.5f, 2.0f, 3.0f }`，下标为档位减一
  - `int TierOf(int count)`，夹到 1 到 5
  - `int TargetTier(int count, bool enabled)`，enabled 为 false 时恒为 1
  - `float MultiplierFor(int count)`
  - `int BonusPercent(int count)`，(倍率 − 1) × 100，AwayFromZero
  - `int BoostedAttack(int baseAttack, int count)`，baseAttack ≤ 0 时原样返回，否则 `Math.Round(baseAttack × 倍率, MidpointRounding.AwayFromZero)`
  - `string BuffLine(int count)`，档位小于 2 返回空串，否则 `"联动 {档位} 台 · 伤害 +{BonusPercent}%"`，间隔号为 U+00B7 前后各一个空格

- [ ] **Step 1: 把 `CoilLinkMath.cs` 链入单测工程，并写失败的测试**

Tests csproj 的 `<ItemGroup>` 里，在 `ArrowTowerFxMath.cs` 那行后加：

```xml
    <Compile Include="../SurvivalLog.EndlessGuard/CoilLinkMath.cs" />
```

新建 `CoilLinkMathTests.cs`：

```csharp
using Xunit;

namespace SurvivalLog.EndlessGuard.Tests;

public class CoilLinkMathTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(5, 5)]
    [InlineData(6, 5)]
    [InlineData(7, 5)]
    [InlineData(int.MaxValue, 5)]
    public void TierOf_ClampsToOneToFive(int count, int expected)
    {
        Assert.Equal(expected, CoilLinkMath.TierOf(count));
    }

    [Theory]
    [InlineData(0, 1.0f)]
    [InlineData(1, 1.0f)]
    [InlineData(2, 1.2f)]
    [InlineData(3, 1.5f)]
    [InlineData(4, 2.0f)]
    [InlineData(5, 3.0f)]
    [InlineData(9, 3.0f)]
    public void MultiplierFor_IsSpecTable(int count, float expected)
    {
        Assert.Equal(expected, CoilLinkMath.MultiplierFor(count));
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 20)]
    [InlineData(3, 50)]
    [InlineData(4, 100)]
    [InlineData(5, 200)]
    [InlineData(12, 200)]
    public void BonusPercent_IsWholeNumber(int count, int expected)
    {
        Assert.Equal(expected, CoilLinkMath.BonusPercent(count));
    }

    [Theory]
    [InlineData(24, 1, 24)]
    [InlineData(24, 2, 29)]      // 28.8 进位
    [InlineData(24, 3, 36)]
    [InlineData(24, 4, 48)]
    [InlineData(24, 5, 72)]
    [InlineData(24, 8, 72)]      // 超 5 台封顶
    [InlineData(7, 3, 11)]       // 10.5 远离零
    [InlineData(0, 5, 0)]        // 非正基础值不变
    [InlineData(-10, 5, -10)]
    public void BoostedAttack_RoundsAwayFromZero(int baseAttack, int count, int expected)
    {
        Assert.Equal(expected, CoilLinkMath.BoostedAttack(baseAttack, count));
    }

    [Theory]
    [InlineData(3, true, 3)]
    [InlineData(0, true, 1)]
    [InlineData(9, true, 5)]
    [InlineData(3, false, 1)]    // 关开关=下一步按 1 档还原
    public void TargetTier_DisabledForcesOne(int count, bool enabled, int expected)
    {
        Assert.Equal(expected, CoilLinkMath.TargetTier(count, enabled));
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, "")]
    [InlineData(2, "联动 2 台 · 伤害 +20%")]
    [InlineData(3, "联动 3 台 · 伤害 +50%")]
    [InlineData(5, "联动 5 台 · 伤害 +200%")]
    [InlineData(7, "联动 5 台 · 伤害 +200%")]
    public void BuffLine_IsSpecText(int count, string expected)
    {
        Assert.Equal(expected, CoilLinkMath.BuffLine(count));
    }
}
```

- [ ] **Step 2: 运行测试，确认失败**

Run: `dotnet test SurvivalLog.EndlessGuard.Tests/SurvivalLog.EndlessGuard.Tests.csproj --filter "FullyQualifiedName~CoilLinkMathTests" --nologo`
Expected: 编译失败，`CS0103` 当前上下文中不存在名称 `CoilLinkMath`。

- [ ] **Step 3: 实现 `CoilLinkMath`**

按 Interfaces 的签名在 `SurvivalLog.EndlessGuard/CoilLinkMath.cs` 实现。`TierOf` 为 `Math.Min(Math.Max(count, 1), MaxCount)`；`MultiplierFor` 取 `Multipliers[TierOf(count) - 1]`；`BuffLine` 先取 `TierOf` 再判断是否小于 2。类头按本仓风格写一句定位与 spec 出处。

- [ ] **Step 4: 运行测试，确认通过**

Run: 同 Step 2。
Expected: 通过 39 项（7+7+6+9+4+6）。

- [ ] **Step 5: Commit（仅在作者要求提交时）**

`feat：磁暴线圈联动数值内核（档位/倍率/联动行文案）与单测`

---

### Task 2: CoilLink 运行时

**Files:**
- Create: `SurvivalLog.EndlessGuard/CoilLink.cs`
- Modify: `SurvivalLog.EndlessGuard/TeslaCoil.cs:11`（加常量）、`:106`（引用常量）
- Modify: `SurvivalLog.EndlessGuard/EndlessGuardPlugin.cs:43`（cfg 字段）、`:70` 之后（cfg 绑定）、`:134` 之后（巡检调用）

**Interfaces:**
- Consumes: Task 1 的 `CoilLinkMath.TargetTier`、`BoostedAttack`、`MultiplierFor`。
- Produces（`internal static class CoilLink`）:
  - `int AppliedTier { get; private set; }`，初值 1，当前已写入的档位
  - `void OnStep()`，GuardTicker 每 2 秒调用一次
  - `IEnumerable<string> HoverLines(Furniture f)`，注册给 Task 3 的内容来源
- Modifies: `TeslaCoil` 新增 `internal const int BaseAttack = 24;`，`InjectTower` 里 `t.Attack = 24` 改为引用它。
- Modifies: `EndlessGuardPlugin` 新增 `internal static ConfigEntry<bool> CoilLinkEnabled;`。

- [ ] **Step 1: 提取基础攻击常量**

`TeslaCoil.cs` 在 `Id` 常量下一行加 `internal const int BaseAttack = 24;`，`InjectTower` 的 `t.Attack = 24;` 改为 `t.Attack = BaseAttack;`。

- [ ] **Step 2: 加 cfg 开关**

`EndlessGuardPlugin.cs`：在 `TeslaCoilEnabled` 字段后加 `CoilLinkEnabled` 字段；在 `TeslaCoilEnabled = Config.Bind(...)` 之后绑定：

```csharp
        CoilLinkEnabled = Config.Bind("Defense", "CoilLinkEnabled", true, "磁暴线圈联动增伤：在场每多一台磁暴线圈，全部线圈伤害一起提高（2 台 +20%、3 台 +50%、4 台 +100%、5 台 +200%，封顶 5 台；不看距离，在场即算）。悬停线圈可见当前联动档位。false=关闭，2 秒内伤害还原。");
```

- [ ] **Step 3: 实现 `CoilLink`**

`OnStep()` 按以下顺序，这是实现者无法自行决定的核心算法：

1. 就绪门：总开关关、`BattleLogicWorld` 未创建、或 `GetAllAgent()` 为空，直接返回，不改 `AppliedTier`。判定写法照抄 `DeviceXpRuntime.AgentsListReady`（它是 private，不能改那个文件）。
2. 枚举在场线圈：写法照抄 `DeviceXpRuntime.DevicesInPlay`，过滤条件改为 `DeviceXpMath.BaseCfgOf(f.AgentConfigId) == TeslaCoil.Id`，收成 `List<Furniture>`。
3. `target = CoilLinkMath.TargetTier(coils.Count, CoilLinkEnabled.Value)`；`expected = CoilLinkMath.BoostedAttack(TeslaCoil.BaseAttack, target)`。
4. 取行：`BagTable.Cm()?._Config_TowerDevice_Dict` → `TryGetValue(TeslaCoil.Id, out row)`。表或行拿不到就返回，不改 `AppliedTier`。
5. 行漂移：`row.Attack != expected` 时记下旧值并写 `row.Attack = expected`。
6. 组件漂移：逐台取 `TowerDeviceComponent`（组件按 Type 索引直达，写法照抄 `DeviceXpRuntime.GetComponent<T>`，同样自带一份 private 副本），`comp != null && comp.Attack != expected` 时调 `comp.OnInit(TeslaCoil.Id)` 并计数。单台异常 catch 后打一条 trace，继续下一台。
7. `target != AppliedTier` 时打 `[Coil] link N={coils.Count} tier={target} ×{MultiplierFor(target):0.0} atk {旧期望值}→{expected} reinit={计数}`，并把 `AppliedTier` 设为 `target`。旧期望值为 `BoostedAttack(BaseAttack, AppliedTier)`。档位没变但第 5、6 步有写入时，打 `[Coil] link fix N={coils.Count} atk {行旧值}→{expected} reinit={计数}`。稳态零写入、零 trace。

档位变化不需要单独的"写入/还原"路径：行改了以后全部线圈的组件攻击力都与期望不符，第 6 步自然让官方重读一遍。

`HoverLines(Furniture f)`：`f` 为空、已销毁（`IsDead`）或不是线圈时直接结束；`AppliedTier` 不大于 1 时结束；否则产出 `CoilLinkMath.BuffLine(AppliedTier)` 一行。

类头写明机制与实证：官方 buff 是常驻状态加缓存（`BuffComponent.GetTalentEffectRatio` 0x30BBC00）；组件攻击力唯一官方写入方是 `OnInit`（0x30CC820，会复位开火计时器）；`FireDevice`（0x290BE40）开头读组件攻击力。并注明每 2 秒识别延迟与计时器复位这两个已知代价，出处 spec §4.7。

- [ ] **Step 4: 接入巡检**

`EndlessGuardPlugin.cs` 的 `GuardTicker.Update` 里，在 `try { TeslaCoil.OnStep(); } ...` 之后加一行，顺序不能颠倒，行注入必须先于档位写入：

```csharp
        try { CoilLink.OnStep(); } catch (Exception e) { EndlessGuardPlugin.Trace("ticker CoilLink: " + e.Message); }
```

- [ ] **Step 5: 构建主工程**

Run: `dotnet build SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj -c Release --nologo`
Expected: `0 个错误`。若报 `CoilLinkMath` 不可见，检查 Task 1 的文件是否在主工程目录下。

- [ ] **Step 6: Commit（仅在作者要求提交时）**

`feat：磁暴线圈联动增伤——巡检档位，改配置行并调官方 OnInit 重快照`

---

### Task 3: 悬停弹窗扩展

**Files:**
- Modify: `SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj`（`<ItemGroup>` 引用块末尾，`0Harmony` 之前）
- Create: `SurvivalLog.EndlessGuard/DeviceHoverContent.cs`
- Create: `SurvivalLog.EndlessGuard/DeviceHeadBarExt.cs`
- Modify: `SurvivalLog.EndlessGuard/EndlessGuardPlugin.cs:100` 之前（`Load()` 末尾）

**Interfaces:**
- Consumes: Task 2 的 `CoilLink.HoverLines`。
- Produces:
  - `internal static class DeviceHoverContent`：`delegate IEnumerable<string> Provider(Furniture f)`；`void Register(Provider provider)`；`bool IsCandidate(Furniture f)`；`string Build(Furniture f)`。
  - `internal static class DeviceHeadBarExt`：`void OnShowName(FurnitureHeadBar bar)`；`void OnLogicUpdate(FurnitureHeadBar bar)`；内含两个 `[HarmonyPatch]` 嵌套类 `ShowHpPatch`、`LogicUpdatePatch`。

- [ ] **Step 1: 补 interop 引用**

主 csproj 引用块里，`AOT` 之前加三条，`HintPath` 与现有条目同目录：

```xml
    <!-- 悬停弹窗扩展（DeviceHeadBarExt）：uGUI 文本节点所需 -->
    <Reference Include="UnityEngine.UI">
      <HintPath>E:\SteamLibrary\steamapps\common\Survival Log\BepInEx\interop\UnityEngine.UI.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="UnityEngine.UIModule">
      <HintPath>E:\SteamLibrary\steamapps\common\Survival Log\BepInEx\interop\UnityEngine.UIModule.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include="UnityEngine.TextRenderingModule">
      <HintPath>E:\SteamLibrary\steamapps\common\Survival Log\BepInEx\interop\UnityEngine.TextRenderingModule.dll</HintPath>
      <Private>false</Private>
    </Reference>
```

- [ ] **Step 2: 实现 `DeviceHoverContent`**

- `IsCandidate(f)`：`f` 非空且 `DeviceXpMath.IsTrackedDevice(f.AgentConfigId) || ModDevices.IsModDevice(f.AgentConfigId)`，即官方四件套、箭塔、线圈及其派生行。
- `Build(f)`：按注册顺序调用各来源，收集非空行，以 `"\n"` 连接；没有任何内容返回空串。单个来源抛异常时 catch、打一条 trace（同文只打首条）并继续下一个来源。

- [ ] **Step 3: 实现 `DeviceHeadBarExt`**

常量：`NodeName = "EG_HoverExt"`、`RefreshSeconds = 0.2f`、`NodeWidth = 240f`、`GapAboveName = 4f`、`Gold = new Color(1f, 201f / 255f, 77f / 255f, 1f)`。

登记表：`Dictionary<IntPtr, Entry>`，键为 `bar.Pointer`。`Entry` 持有 `FurnitureHeadBar Bar`、`RectTransform Rt`、`GameObject Go`、`UnityEngine.UI.Text Text`、`string Last`、`float NextRefresh`。

`OnShowName(bar)`，由 `ShowHpPatch` 在第三个参数为真时调用：

1. 总开关关、`bar` 为空、`bar.Obj_Name` 或 `bar.Text_Name` 为空，返回。后一种情况打一次 trace 提示 prefab 漂移。
2. 反查家具，拿不到或不是 `IsCandidate`，返回。
3. 取得或新建 `Entry`：登记表里已有同键项但它的 `Bar` 或 `Bar.Obj_Name` 已为空时，先移除再新建。然后调 `Push`，并把 `NextRefresh` 设为 `Time.unscaledTime + RefreshSeconds`。

`OnLogicUpdate(bar)`，每帧被调：

1. 登记表没有这个键，返回。
2. `entry.Bar` 为空或 `entry.Bar.Obj_Name` 为空（头条已销毁），移除该项，返回。
3. `Obj_Name.activeInHierarchy` 为假，返回。
4. 未到 `NextRefresh`，返回；到了就推后 `RefreshSeconds` 再 `Push`。
5. 每累计 64 次调用清扫一遍登记表，移除头条已销毁的项。

`Push(entry)`：反查家具并 `Build`，反查失败取空串。文本与 `Last` 相同则返回。否则记下 `Last`；文本为空时把 `Go` 设为不可见（`Go` 尚未创建则什么都不做）并返回；文本非空且 `Go` 尚未创建时先 `CreateNode`；然后写 `Text.text`、把 `Rt.sizeDelta` 设为 `(NodeWidth, Text.preferredHeight)`、`Go.SetActive(true)`。

`CreateNode(entry)`，照官方 `NewTagRowText` 的做法（0x303B450）：

- `Object.Instantiate(bar.Text_Name.gameObject, bar.Obj_Name.transform, false)`，返回值按 `ArrowTowerModel.cs:304` 的写法 `TryCast<GameObject>()`。
- `go.name = NodeName`；取 `RectTransform` 与 `UnityEngine.UI.Text`。
- `Text`：`resizeTextForBestFit = false`；`fontSize = bar.Text_Name.fontSize`；`horizontalOverflow = HorizontalWrapMode.Overflow`；`verticalOverflow = VerticalWrapMode.Overflow`；`alignment = TextAnchor.MiddleCenter`；`supportRichText = true`；`color = Gold`；`raycastTarget = false`。
- `RectTransform`：`anchorMin = anchorMax = (0.5, 1)`；`pivot = (0.5, 0)`；`anchoredPosition = (0, GapAboveName)`；`localScale` 沿用 `bar.Text_Name.rectTransform.localScale`。
- 本会话首次创建时打一条布局 trace，供实机校准：名字文本与 `Obj_Name` 的 rect 宽高、锚点、枢轴、本地缩放，名字的 `fontSize`、`resizeTextForBestFit` 及上下限、`alignment`、两个溢出模式、颜色。

反查家具：`BattleShowWorld.Instance._AgentModelManager.GetAgentModel(bar.showInstanceId)` → `model.logicInstanceId` → `BattleLogicWorld.Instance._AgentManager.GetAgent(...)` → `TryCast<Furniture>()`。任一步不可达返回空。

两个补丁类，签名按本仓约定钉死：

- `ShowHpPatch`：`AccessTools.Method(typeof(FurnitureHeadBar), "ShowHp", new[] { typeof(int), typeof(int), typeof(bool), typeof(int) })`；`Postfix(FurnitureHeadBar __instance, bool __2)`，`__2` 为真时调 `OnShowName`。
- `LogicUpdatePatch`：`AccessTools.Method(typeof(FurnitureHeadBar), "OnLogicUpdate", new[] { typeof(float) })`；`Postfix(FurnitureHeadBar __instance)` 调 `OnLogicUpdate`。

两个后缀各自 try/catch，异常打 trace，同文只打首条。挂载走现有的逐类自动装配，不需要额外注册。

- [ ] **Step 4: 注册联动内容来源**

`EndlessGuardPlugin.cs` 的 `Load()` 里，`SurvivalLog.ModShared.WelcomeTip.Install(Log);` 之前加：

```csharp
        DeviceHoverContent.Register(CoilLink.HoverLines);
```

- [ ] **Step 5: 构建主工程**

Run: `dotnet build SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj -c Release --nologo`
Expected: `0 个错误`。

- [ ] **Step 6: Commit（仅在作者要求提交时）**

`feat：悬停弹窗扩展——官方头条内自有文本节点与内容来源注册表，显示联动 buff`

---

### Task 4: 文档、挂点登记、最终验证与交付

**Files:**
- Modify: `SurvivalLog.EndlessGuard/DESIGN.md:16`（§1 功能清单）、`:148` 之后（新增 §2.9）、`:154`（§3 表）、`:171`（§4 表）、`:226`（§8 挂点）、`:243`（§9 清单）
- Modify: `README.md:19`（中文功能条目）、`:64`（cfg 表）、`:80`（英文条目）、`:86`（英文配置说明）
- Modify: `SurvivalLog.EndlessGuard/CHANGELOG.md:6`（"未定号"小节）
- Modify: `E:\Game\Mod\survivallog-mods\suite\tools\gamekb\moddeps.json`（`EndlessGuard` 节点）

**Interfaces:**
- Consumes: Task 1 到 3 的全部产出。
- Produces: 可交给作者实机验证的构建与清单。

- [ ] **Step 1: DESIGN.md**

- §1 清单加第 7 项"磁暴线圈联动增伤"。
- 新增 `### 2.9 功能 7：磁暴线圈联动增伤 + 悬停弹窗扩展`，内容取自 spec §2、§3、§4、§5：档位表；状态式巡检写行加官方重读；漂移核对；悬停自有节点与两处后缀；稳定性对照表；并写明旧"补推 1114"被 `Furniture_HideHeadBar` 重置冲掉这一根因，纠正 §2.7 第 4 点的旧表述。
- §3 表加 `CoilLinkMath.cs`、`CoilLink.cs`、`DeviceHoverContent.cs`、`DeviceHeadBarExt.cs` 四行。
- §4 表加 `Defense.CoilLinkEnabled` 一行。
- §8 挂点清单加两条 postfix：`FurnitureHeadBar::ShowHp(Int32,Int32,Boolean,Int32)`（0x3040070）、`FurnitureHeadBar::OnLogicUpdate(Single)`（0x303BD10），基线注明实机 11-26 构建；另记非挂点调用 `TowerDeviceComponent::OnInit(Int32)`（0x30CC820）。
- §9 加一条 2026-11-29 记录。

- [ ] **Step 2: README.md**

第 19 行（箭塔条目）之后加中文条目：

```markdown
- **磁暴线圈联动增伤**（默认开）：在场的磁暴线圈越多，每一台的伤害越高——2 台 +20%、3 台 +50%、4 台 +100%、5 台 +200%（封顶 5 台，不看距离，摆下就算）。拆掉一台就跟着降档，只剩 1 台恢复原伤害。鼠标悬停线圈时，名字上方多一行金色的「联动 N 台 · 伤害 +X%」。放、拆后 2 秒内生效；不写游戏存档。
```

第 64 行（`Defense.ArrowTowerEnabled`）之后加 cfg 行：

```markdown
| Defense.CoilLinkEnabled | true | 磁暴线圈联动增伤：在场线圈 2 台 +20%、3 台 +50%、4 台 +100%、5 台 +200%（封顶 5 台，不看距离）；悬停线圈显示当前联动档位。false=关闭，2 秒内伤害还原 |
```

第 80 行之后加英文条目：

```markdown
- Tesla coil link damage (default on): the more tesla coils are placed, the harder each one hits — 2 coils +20%, 3 +50%, 4 +100%, 5 +200% (capped at 5, distance irrelevant). Removing one drops the tier; a lone coil deals base damage. Hovering a coil adds a gold line above its name with the current link count and bonus. Takes effect within 2 seconds of placing or removing; never touches the game save.
```

第 86 行的键位列举里补上 `Defense.CoilLinkEnabled`。

- [ ] **Step 3: CHANGELOG.md**

"未定号"小节顶部加：

```markdown
- **新增：磁暴线圈联动增伤**：在场磁暴线圈按台数分档提高全部线圈伤害（2 台 +20%、3 台 +50%、4 台 +100%、5 台 +200%，封顶 5 台，不看距离）；拆台即降档，只剩 1 台恢复原伤害。悬停线圈时名字上方新增一行金色联动提示，跟随官方悬停条显隐，不与官方名字互相覆盖。新增开关 `Defense.CoilLinkEnabled`。零存档写入。
```

- [ ] **Step 4: moddeps.json**

`EndlessGuard.harmony` 数组加两项，`configFields` 之前的位置不动：

```json
  {
   "type": "GameCore.HotUpdate.Battle.Show.FurnitureHeadBar",
   "method": "ShowHp",
   "params": 4
  },
  {
   "type": "GameCore.HotUpdate.Battle.Show.FurnitureHeadBar",
   "method": "OnLogicUpdate",
   "params": 1
  },
```

`apis` 数组末尾加一条备注字符串：`CoilLink 在档位变化时改写线圈配置行(99006) Attack 并调官方 TowerDeviceComponent.OnInit 重快照; Zombie.TakeHpDamage 保持只读不挂`。该文件在单独的 suite 仓，只动这一个文件，不提交。

- [ ] **Step 5: 最终验证**

Run: `dotnet build SurvivalLog.EndlessGuard/SurvivalLog.EndlessGuard.csproj -c Release --nologo`
Expected: `0 个错误`，产物 `SurvivalLog.EndlessGuard\bin\Release\SurvivalLog.EndlessGuard.dll`。

Run: `dotnet test SurvivalLog.EndlessGuard.Tests/SurvivalLog.EndlessGuard.Tests.csproj --nologo`
Expected: 全部通过，原有测试无回退。

- [ ] **Step 6: 交付清单**

向作者交付，不报"修好"：

- 构建产物路径与单测结果（新增 39 项，全量通过数）。
- 明确列出未验证的部分：全部运行时行为，包括巡检写行、官方重读、悬停节点显示。
- spec §8 的 9 步实机清单，原文照抄。
- 提醒作者看 `EndlessGuard_trace.txt` 的三类行：`[Coil] link N=…`、`[Coil] link fix …`、`[Hover] ext layout …`。
- 提醒作者两处等实机结果再定的调整：布局常量按第 1 步的布局 trace 与截图微调；截图里联动行看不清时，按 spec §9 给节点单独加 `CanvasGroup` 并开 `ignoreParentGroups`。

- [ ] **Step 7: Commit（仅在作者要求提交时）**

`docs：磁暴线圈联动增伤设计落地文档与挂点登记`
