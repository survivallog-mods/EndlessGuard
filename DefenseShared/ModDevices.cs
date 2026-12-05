using System;
using System.Collections.Generic;

namespace SurvivalLog.DefenseShared;

/// <summary>
/// 本 mod 注入的防御设备总表——新增设备在这里登记一行，通用处理自动覆盖：专属图标落盘、被僵尸咬掉血、
/// 失联模型自愈。设备各自的四表注入与模型供给仍在自己的类里（各 mod 自己的设备类）。
/// 模型本身的选取/耐久契约见 DeviceModel（模型供给后必须调 Finalize）。
/// </summary>
internal static partial class ModDevices
{
    internal sealed class Def
    {
        /// <param name="id">设备配置 ID（四表统一）</param>
        /// <param name="iconFile">内嵌图标文件名（Resources\ 下），落盘到 WebUI\Res\Icon\ 同名</param>
        /// <param name="biteByAll">被全部僵尸啃咬（每口伤害=该僵尸攻击力，同官方阻挡型设备）；false=仅官方规则表点名的僵尸可咬</param>
        internal Def(int id, string iconFile, bool biteByAll = false)
        {
            Id = id;
            IconFile = iconFile;
            IconResource = typeof(ModDevices).Assembly.GetName().Name + ".Resources." + iconFile;
            BiteByAll = biteByAll;
        }

        internal readonly int Id;
        internal readonly string IconFile;
        internal readonly string IconResource;
        internal readonly bool BiteByAll;

        /// <summary>图标在 WebUI 里的相对路径：制作等界面把 &lt;img src=product.icon&gt; 直绑相对路径，
        /// 按 &lt;游戏根&gt;/SurvivalLog_Data/StreamingAssets/WebUI/ 下的普通文件解析。</summary>
        internal string IconWeb => "../../Res/Icon/" + IconFile;
    }

    internal static readonly List<Def> All = new();

    internal static Func<int, int> BaseCfgOf { get; set; } = cfgId => cfgId;

    internal static Func<int, bool> ExtraDevices { get; set; }

    internal static void Register(Def d)
    {
        if (d == null) return;
        foreach (var x in All)
            if (x.Id == d.Id) return;
        All.Add(d);
    }

    /// <summary>配置 ID（含派生等级行）是否属于本 mod 的设备。</summary>
    internal static bool IsModDevice(int cfgId)
    {
        var baseCfg = BaseCfgOf(cfgId);
        foreach (var d in All)
            if (d.Id == baseCfg) return true;
        return false;
    }

    internal static bool IsCandidate(int cfgId) => IsModDevice(cfgId) || ExtraDevices?.Invoke(cfgId) == true;

    /// <summary>配置 ID（含派生等级行）的设备是否被全部僵尸啃咬。</summary>
    internal static bool BiteByAll(int cfgId)
    {
        var baseCfg = BaseCfgOf(cfgId);
        foreach (var d in All)
            if (d.Id == baseCfg) return d.BiteByAll;
        return false;
    }

    internal static void Clear()
    {
        All.Clear();
        BaseCfgOf = cfgId => cfgId;
        ExtraDevices = null;
    }
}
