using System.Collections.Generic;
using UnityEngine;

namespace SurvivalLog.EndlessGuard;

/// <summary>光棱塔一次开火的全部信息。**回收对象**：处理器当帧读完，不得持有引用（下一次开火即复用）。</summary>
internal sealed class PrismFireEvent
{
    /// <summary>主塔家具 InstanceId。</summary>
    internal long MainId;
    /// <summary>主目标躯干中心（官方 FireDevice 实际受击者，开火窗口内捕获，取受击瞬间的逻辑位）；
    /// 任一分量为 NaN = 本发无受击（不扩散、不显示）。</summary>
    internal Vector3 Target;
    /// <summary>主目标脚位（逻辑位，贴地）——冲击光波贴地用。</summary>
    internal Vector3 TargetFeet;
    /// <summary>支援塔数；合束后的攻击力（不含天赋）。</summary>
    internal int SupportCount, TotalDamage;
    internal readonly List<long> SupporterIds = new();
    /// <summary>各支援塔逻辑位（贴地）。</summary>
    internal readonly List<Vector3> SupporterOrigins = new();
    /// <summary>各支援光束的终点逻辑位（贴地）：直连主塔的为 NaN（= 主塔出射点），接力的是它连着的那座塔。</summary>
    internal readonly List<Vector3> SupporterTo = new();
    /// <summary>各扩散目标躯干中心。</summary>
    internal readonly List<Vector3> DiffusionTargets = new();

    internal void Reset()
    {
        MainId = 0;
        Target = new Vector3(float.NaN, float.NaN, float.NaN);
        TargetFeet = Vector3.zero;
        SupportCount = 0;
        TotalDamage = 0;
        SupporterIds.Clear();
        SupporterOrigins.Clear();
        SupporterTo.Clear();
        DiffusionTargets.Clear();
    }
}
