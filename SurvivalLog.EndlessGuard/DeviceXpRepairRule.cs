using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SurvivalLog.DefenseShared;
using SurvivalLog.ModShared;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 经验派生等级行（99112..99155）的修理规则覆盖——共享的 <see cref="DeviceRepairRule"/> 负责把本 mod 设备
/// 追加进官方 HpPerUnit 表；本类紧随其后补派生等级行，并兜底未启用修理零件时的配方回退。
/// </summary>
internal static class DeviceXpRepairRule
{
    private const string HpPerUnitKey = "TowerDeviceRepairHpPerUnit";

    private static bool _done;                 // 病态熔断：行缺失/异常后不再重试刷屏
    private static int _injects;
    private const int MaxInjects = 10;
    private static string _lastErr;

    private static void WarnOnce(string line)
    {
        if (line == _lastErr) return;
        _lastErr = line;
        EndlessGuardPlugin.Trace(line);
    }

    /// <summary>GuardTicker 每 2 秒调用，紧随 <see cref="DeviceRepairRule.OnStep"/> 之后（依赖箭塔基础值已写入表）。不受 Defense.XPEnabled 影响——可修理性与经验系统无关。</summary>
    internal static void OnStep() => EnsureDerivedRowCoverage();

    /// <summary>派生等级行 HpPerUnit 覆盖（幂等复核；表未装好＝下轮再试；行缺失/为空＝置 done 打一条不刷屏）。</summary>
    private static void EnsureDerivedRowCoverage()
    {
        if (_done) return;
        try
        {
            var dict = BagTable.Cm()?._Config_GlobalSetting_Dict;
            if (dict == null || dict.Count == 0) return;   // 装表中，下轮再试（不置 done）
            if (!dict.TryGetValue(HpPerUnitKey, out var row) || row == null)
            {
                _done = true;
                EndlessGuardPlugin.Trace("[XP] repair hpPerUnit miss: GlobalSetting 无 " + HpPerUnitKey + " 行（表版本差异，跳过）");
                return;
            }
            var raw = row.Params3;
            if (string.IsNullOrEmpty(raw))
            {
                _done = true;
                EndlessGuardPlugin.Trace("[XP] repair hpPerUnit miss: " + HpPerUnitKey + ".Params3 为空（无参照值，跳过）");
                return;
            }

            var per = DeviceRepairRule.Parse(raw);
            var adds = new List<string>();
            foreach (var b in DeviceXpMath.TrackedBaseIds)
            {
                if (!per.TryGetValue(b, out var v) || v <= 0f) continue;   // 该设备无参照：不造数值（箭塔的基础值由 DeviceRepairRule 先行登记）
                for (var lv = 2; lv <= 5; lv++)
                {
                    var rid = DeviceXpMath.RowIdFor(b, lv);
                    if (rid > 0 && !per.ContainsKey(rid)) adds.Add(rid + ":" + DeviceRepairRule.Fmt(v));
                }
            }
            if (adds.Count == 0) return;   // 已覆盖（不置 done：每 2 秒复核，官方重建配置表后自动重放）
            if (++_injects > MaxInjects)
            {
                _done = true;             // 正常每会话 1 次（官方重建表一次 +1）；连续超限＝登记未保留，停手防刷
                EndlessGuardPlugin.Trace("[XP] repair hpPerUnit 重放超限，停止复核");
                return;
            }
            row.Params3 = raw.TrimEnd(';') + ";" + string.Join(";", adds);
            EndlessGuardPlugin.Trace("[XP] repair hpPerUnit +" + adds.Count + " 条（派生等级行可修理）");
        }
        catch (Exception e)
        {
            _done = true;                 // 病态不重试刷屏；一次 trace 留痕
            EndlessGuardPlugin.Trace("[XP] repair hpPerUnit: " + e.Message);
        }
    }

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
