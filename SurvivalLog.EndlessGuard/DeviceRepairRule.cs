using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using SurvivalLog.ModShared;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 防御设备修理规则覆盖（2026-11-29 作者实机反馈：磁暴线圈、升级过的沙包点「修理」耐久不涨）。
/// 根因（实机 11-26 版反汇编）：官方修塔先算材料，算不出来直接返回——不修、不提示。
/// <c>AE_RepairTowerDevice.Run</c>（0x31B1360）→ <c>TowerRepairMaterial.BuildCost</c>（0x29125F0）返回空，即在 0x31B1578 返回 false。
/// BuildCost 两条路都按**设备配置 ID** 查官方表，本 mod 注入的行（箭塔 99005、线圈 99006、派生等级行 99112..99155）都没登记：
/// ① 启用修理零件时（GlobalSetting「TowerDeviceRepairPartItemId」.Params1 &gt; 0）：<c>GetUnits</c>（0x2913890）查
///    「TowerDeviceRepairHpPerUnit」.Params3（格式「id:每件回耐久;…」，ParseHpPerUnit 0x2913BB0），表 miss 即按 0 件 → 费用为空。
/// ② 未启用零件时：<c>ConfigManager.FindTowerDeviceRecipe</c>（0x2FE9200，全游戏唯一调用方＝官方修理算料）按「产物→设备」
///    映射查配方，派生等级行没有对应产物，miss → 费用为空。
/// 修复（2026-11-29 作者批准；与咬伤规则 EnsureBiteRuleCoverage 同一套路）：
/// ① 把本 mod 设备与派生行 id 追加进 HpPerUnit 表——派生行照抄基础设备的值，箭塔/线圈取电锯（36004）的值（作者定）；
///    幂等，每 2 秒复核，官方静态缓存检测到原串变化后自动重析（GetHpPerUnit 0x2913750 先比对原串引用）。
/// ② <c>FindTowerDeviceRecipe</c> 后缀：派生等级行查不到时返回基础设备的配方。
/// 该表与该方法只被修理链路读取（BuildCost 的调用方：RepairChoreManager、Furniture 修理按钮三处、Run；GetUnits 另有机器人取件）。
/// </summary>
internal static class DeviceRepairRule
{
    private const string HpPerUnitKey = "TowerDeviceRepairHpPerUnit";
    private const string PartItemKey = "TowerDeviceRepairPartItemId";
    private const string CostRatioKey = "TowerDeviceRepairCostRatio";
    private const int ChainsawCfgId = 36004;   // 参照：箭塔/线圈的每件回耐久取电锯值（作者 2026-11-29 定）

    private static bool _done;                 // 病态熔断：行缺失/异常后不再重试刷屏
    private static bool _traced;               // 一次性取证：官方两张表的原串
    private static int _injects;
    private const int MaxInjects = 10;
    private static string _lastErr;

    private static void WarnOnce(string line)
    {
        if (line == _lastErr) return;
        _lastErr = line;
        EndlessGuardPlugin.Trace(line);
    }

    /// <summary>GuardTicker 每 2 秒调用。不受 Defense.XPEnabled 影响——可修理性与经验系统无关。</summary>
    internal static void OnStep() => EnsureHpPerUnitCoverage();

    /// <summary>HpPerUnit 表覆盖（幂等复核；表未装好＝下轮再试；行缺失/为空＝置 done 打一条不刷屏）。</summary>
    private static void EnsureHpPerUnitCoverage()
    {
        if (_done) return;
        try
        {
            var dict = BagTable.Cm()?._Config_GlobalSetting_Dict;
            if (dict == null || dict.Count == 0) return;   // 装表中，下轮再试（不置 done）
            if (!dict.TryGetValue(HpPerUnitKey, out var row) || row == null)
            {
                _done = true;
                EndlessGuardPlugin.Trace("[Repair] hpPerUnit miss: GlobalSetting 无 " + HpPerUnitKey + " 行（表版本差异，跳过）");
                return;
            }
            var raw = row.Params3;
            if (!_traced)
            {
                // 一次性取证（注入前打，保留官方原串）：确认当前游戏数据走哪条算料路（partItemId>0＝修理零件路）
                _traced = true;
                var part = dict.TryGetValue(PartItemKey, out var p) && p != null ? p.Params1 : 0;
                var ratio = dict.TryGetValue(CostRatioKey, out var c) && c != null ? c.Params3 : "";
                EndlessGuardPlugin.Trace("[Repair] rule partItemId=" + part + " hpPerUnit=\"" + raw + "\" costRatio=\"" + ratio + "\"");
            }
            if (string.IsNullOrEmpty(raw))
            {
                _done = true;
                EndlessGuardPlugin.Trace("[Repair] hpPerUnit miss: " + HpPerUnitKey + ".Params3 为空（无参照值，跳过）");
                return;
            }

            var per = Parse(raw);
            per.TryGetValue(ChainsawCfgId, out var refChain);
            var adds = new List<string>();
            var modValue = new Dictionary<int, float>();
            foreach (var d in ModDevices.All)
            {
                if (per.ContainsKey(d.Id) || refChain <= 0f) continue;
                modValue[d.Id] = refChain;
                adds.Add(d.Id + ":" + Fmt(refChain));
            }
            foreach (var b in DeviceXpMath.TrackedBaseIds)
            {
                if (!per.TryGetValue(b, out var v) || v <= 0f)
                    v = modValue.TryGetValue(b, out var mv) ? mv : 0f;   // 箭塔的基础值＝上面按电锯登记的值
                if (v <= 0f) continue;                                   // 该设备无参照：不造数值
                for (var lv = 2; lv <= 5; lv++)
                {
                    var rid = DeviceXpMath.RowIdFor(b, lv);
                    if (rid > 0 && !per.ContainsKey(rid)) adds.Add(rid + ":" + Fmt(v));
                }
            }
            if (adds.Count == 0) return;   // 已覆盖（不置 done：每 2 秒复核，官方重建配置表后自动重放）
            if (++_injects > MaxInjects)
            {
                _done = true;             // 正常每会话 1 次（官方重建表一次 +1）；连续超限＝登记未保留，停手防刷
                EndlessGuardPlugin.Trace("[Repair] hpPerUnit 重放超限，停止复核");
                return;
            }
            row.Params3 = raw.TrimEnd(';') + ";" + string.Join(";", adds);
            EndlessGuardPlugin.Trace("[Repair] hpPerUnit +" + adds.Count + " 条（本 mod 设备+派生行可修理）");
        }
        catch (Exception e)
        {
            _done = true;                 // 病态不重试刷屏；一次 trace 留痕
            EndlessGuardPlugin.Trace("[Repair] hpPerUnit: " + e.Message);
        }
    }

    /// <summary>解析官方原串「id:value;…」（容忍空段/坏段——官方解析器自己也是 LogError 后跳过）。</summary>
    private static Dictionary<int, float> Parse(string raw)
    {
        var per = new Dictionary<int, float>();
        foreach (var seg in raw.Split(';'))
        {
            var p = seg.Trim().Split(':');
            if (p.Length != 2) continue;
            if (!int.TryParse(p[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
            if (!float.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) continue;
            per[id] = v;
        }
        return per;
    }

    private static string Fmt(float v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>派生等级行查不到配方时返回基础设备的配方（修 Lv3 沙包的材料＝修普通沙包的材料）。
    /// 基础行不是派生行，递归一层即止；非派生行与查得到的结果一律原样。</summary>
    [HarmonyPatch]
    internal static class FindRecipePatch
    {
        // 签名钉死（实机 11-26 dump：public Config_ProductionList FindTowerDeviceRecipe(Int32)）
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(GameCore.HotUpdate.ConfigManager), "FindTowerDeviceRecipe", new[] { typeof(int) });

        private static void Postfix(int __0, ref GameCore.HotUpdate.Config_ProductionList __result)
        {
            try
            {
                if (__result != null) return;
                if (!DeviceXpMath.TrySplitDerivedRow(__0, out var baseCfg, out _)) return;
                __result = BagTable.Cm()?.FindTowerDeviceRecipe(baseCfg);
            }
            catch (Exception e) { WarnOnce("[Repair] findRecipe: " + e.Message); }
        }
    }
}
