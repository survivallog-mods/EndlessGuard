using System;
using System.Reflection;
using GameCore.HotUpdate.Battle.Show;
using HarmonyLib;
using UnityEngine;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 光棱塔命中音效。官方设备命中丧尸的音效在 TowerDefenseShowManager.PlayStrikeFx 里按设备 ID 内联选择，
/// 只认尖刺 36002 / 电网 36003 / 电锯 36004；其余 ID 走默认分支——只放通用 HitEffect 粒子，**无音效**（mod 的 99007 因此静默）。
/// 这里在 PlayStrikeFx 之后为光棱塔补放「电网命中音」（游戏音频库里没有光束类音效，设备命中丧尸的只有这三个：
/// Tower_Hit_ElecFence_21 / Chainsaw_21 / SpikeCounter_01），复用官方 PlayDeviceHitSfx：按 ID 选音表、0.2 s 同 ID 节流、
/// 随机变体、官方音量。命中点取官方 GetHitAnchor（与官方设备同口径）。
/// 触发链是官方的：FireDevice 伤害 → DeviceFired 事件 → OnDeviceFired → PlayStrikeFx；空放（无命中）不会到这里，与特效「无命中不显示」一致。
/// </summary>
[HarmonyPatch]
internal static class PrismHitSoundPatch
{
    private const int ElectricNetConfigId = 36003;   // 借用电网的命中音表（TowerDefenseShowManager.DeviceConfigId_ElectricNet 同值）

    private static int _traced;
    private static string _lastWarn;

    private static MethodBase TargetMethod() =>
        AccessTools.Method(typeof(TowerDefenseShowManager), "PlayStrikeFx");

    private static void Postfix(TowerDefenseShowManager __instance, AgentModel deviceModel, AgentModel zombieModel)
    {
        try
        {
            if (__instance == null || deviceModel == null || zombieModel == null) return;
            if (deviceModel.configId != PrismTower.Id) return;          // 非光棱塔：一次比较即出
            var at = TowerDefenseShowManager.GetHitAnchor(zombieModel);
            __instance.PlayDeviceHitSfx(ElectricNetConfigId, at);
            if (_traced++ < 3)
                EndlessGuardPlugin.Trace("[Prism] hit sfx at " + at.ToString("0.##"));
        }
        catch (Exception e)
        {
            var line = "[Prism] sfx: " + e.Message;
            if (line == _lastWarn) return;
            _lastWarn = line;
            EndlessGuardPlugin.Trace(line);
        }
    }
}
