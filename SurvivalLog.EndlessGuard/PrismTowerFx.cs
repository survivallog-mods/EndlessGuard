using System;
using System.Collections.Generic;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using GameCore.HotUpdate.Battle.Show;
using SurvivalLog.ModShared;
using UnityEngine;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 光棱塔特效组件（挂模型根）：待机镜组旋转 + 能量柱 / 镜面呼吸辉光 + 警戒扫描；只在收到本塔的 PrismFired（与伤害同帧）时画开火。
/// 形态绘制全部委托 PrismFxPainter（与离线自测共用源码，改外观只动 ModShared）。
/// 事件载荷是回收对象：收到即拷贝到本组件的列表，下一次开火前不再依赖它。
/// </summary>
internal sealed class PrismTowerFx : MonoBehaviour
{
    private const float DefaultRange = 6.0f;    // 配置行读不到时的兜底（=PrismTower.InjectTower 的 AttackRange，单塔基础射程）
    private const float FireTime = 0.5f;
    private const float RigDegPerSec = 10f;

    private static float _range = -1f;

    /// <summary>索敌半径=配置行射程（塔座起算的水平半径）。</summary>
    private static float SearchRange
    {
        get
        {
            if (_range < 0f)
            {
                _range = DefaultRange;
                try
                {
                    var td = BaseSingleton<ConfigManager>.Instance?.FindTowerDevice(PrismTower.Id);
                    if (td != null && td.AttackRange > 0f) _range = td.AttackRange;
                }
                catch { }
            }
            return _range;
        }
    }

    private Transform _model;
    private Transform _rig;
    private PrismFxPainter _painter;
    private float _stateT, _scanTimer, _alert, _t;
    private bool _firing, _ready;
    private int _errCount;
    private readonly List<Vector3> _candPos = new();
    private readonly List<Vector3> _supportFrom = new();
    private readonly List<Vector3> _supportTo = new();
    private readonly List<Vector3> _diffTargets = new();
    private Vector3 _target, _targetFeet;
    private int _supportCount;

    public PrismTowerFx(IntPtr p) : base(p) { }
    public PrismTowerFx() { }

    public void Init(AssetBundle bundle, GameObject model)
    {
        try
        {
            _model = model.transform;
            var core = LoadMat(bundle, "Assets/PrismTowerBundle/Fx_PrismCore.mat");
            var glow = LoadMat(bundle, "Assets/PrismTowerBundle/Fx_PrismGlow.mat");
            var ring = LoadMat(bundle, "Assets/PrismTowerBundle/Fx_PrismRing.mat");
            if (core == null || glow == null || ring == null)
            {
                Trace("[PrismFx] FAIL 特效材质缺失 core=" + (core != null) + " glow=" + (glow != null) + " ring=" + (ring != null));
                return;
            }
            _rig = FindDeep(_model, "MirrorRig");
            _painter = new PrismFxPainter(_model, core, glow, ring);
            PrismForward.PrismFired += OnPrismFired;
            _painter.Hide();
            _ready = true;
            Trace("[PrismFx] init ok pos=" + _model.position + " scale=" + _model.lossyScale.y + " rig=" + (_rig != null)
                  + " glass=" + (_painter != null));
        }
        catch (Exception e) { Trace("[PrismFx] init: " + e.Message); }
    }

    public void Update()
    {
        if (!_ready) return;
        try
        {
            var udt = Time.unscaledDeltaTime;     // 待机用真实时间：暂停时镜组仍在转、仍在呼吸
            _t += udt;
            if (_rig != null && !_firing) _rig.Rotate(0f, RigDegPerSec * udt, 0f, Space.World);   // 开火时镜组锁角（原版：发射前机构停转）
            _scanTimer -= udt;
            if (_scanTimer <= 0f)
            {
                _scanTimer = 0.3f;
                Scan();
            }
            _alert += ((_candPos.Count > 0 ? 1f : 0f) - _alert) * Mathf.Clamp01(udt * 6f);
            _painter.Breathe(_t, _alert);

            if (_firing)
            {
                _stateT += Time.deltaTime;       // 开火节奏随暂停冻结
                var phase = _stateT / FireTime;
                if (phase >= 1f)
                {
                    _firing = false;
                    _painter.Hide();
                }
                else
                {
                    _painter.DrawFire(_target, _targetFeet, _supportFrom, _supportCount, _diffTargets, phase, _t, _supportTo);
                }
            }
        }
        catch (Exception e)
        {
            if (_errCount++ < 5) Trace("[PrismFx] update: " + e.Message);
        }
    }

    /// <summary>只认本塔（该家具的 show 模型=本组件所在模型）：收到即拷贝载荷，进入 0.5 s 开火序列。</summary>
    private void OnPrismFired(PrismFireEvent e)
    {
        try
        {
            if (e == null || !_ready || float.IsNaN(e.Target.y) || !IsOwnModel(e.MainId)) return;   // 无主目标位：画不了，本发不显示
            _target = e.Target;
            _targetFeet = e.TargetFeet;
            _supportCount = e.SupportCount;
            _supportFrom.Clear();
            _supportFrom.AddRange(e.SupporterOrigins);
            _supportTo.Clear();
            _supportTo.AddRange(e.SupporterTo);
            _diffTargets.Clear();
            _diffTargets.AddRange(e.DiffusionTargets);
            _stateT = 0f;
            _firing = true;
        }
        catch (Exception ex) { if (_errCount++ < 5) Trace("[PrismFx] fired: " + ex.Message); }
    }

    /// <summary>家具 show 模型是否就是本组件所在的模型根（按模型实例比对，相邻塔不会串台；模型解析不到退回位姿比对）。</summary>
    private bool IsOwnModel(long furnitureId)
    {
        GameObject obj = null;
        try
        {
            var amm = BaseSingleton<BattleShowWorld>.Instance?._AgentModelManager;
            if (amm != null)
            {
                long showId = 0;
                try
                {
                    var f = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAgent(furnitureId)?.TryCast<Furniture>();
                    showId = f != null ? f.ShowInstanceId : 0;
                }
                catch { }
                AgentModel m = null;
                if (showId != 0) try { m = amm.GetAgentModel(showId); } catch { }
                if (m == null) try { m = amm.GetAgentModelByLogicInstanceId(furnitureId); } catch { }
                if (m == null) try { m = amm.GetAgentModel(furnitureId); } catch { }
                if (m != null) obj = m.Obj;
            }
        }
        catch { }
        if (obj != null) return obj == gameObject;
        var dxz = OwnLogicPos(furnitureId);
        if (!dxz.HasValue) return false;
        var d = dxz.Value - _model.position;
        return d.x * d.x + d.z * d.z <= 1f;
    }

    /// <summary>按名找后代（含失活）：模型经 DeviceModel.Finalize 后现有子件被整体归入 State01 节点，
    /// Transform.Find 只搜直接子节点会落空（首版实机 rig=False，镜组不转）。</summary>
    private static Transform FindDeep(Transform root, string name)
    {
        var all = root.GetComponentsInChildren<Transform>(true);
        for (var i = 0; i < all.Length; i++)
            if (all[i] != null && all[i].name == name) return all[i];
        return null;
    }

    private static Vector3? OwnLogicPos(long furnitureId)
    {
        try
        {
            var a = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAgent(furnitureId);
            return TeslaCoilFx.GetComp<TransformComponent>(a)?.Position;
        }
        catch { return null; }
    }

    /// <summary>配置行射程内的活丧尸 → 待机警戒候选（只影响呼吸幅度）。</summary>
    private void Scan()
    {
        _candPos.Clear();
        try
        {
            if (!BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return;
            var all = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAllAgent();
            if (all == null) return;
            var o = _model.position;
            var range = SearchRange;
            for (var i = 0; i < all.Count; i++)
            {
                try
                {
                    var z = all[i]?.TryCast<Zombie>();
                    if (z == null || z.IsDead) continue;
                    var tc = TeslaCoilFx.GetComp<TransformComponent>(z);
                    if (tc == null) continue;
                    var p = tc.Position;
                    var dx = p.x - o.x;
                    var dz = p.z - o.z;
                    if (dx * dx + dz * dz > range * range) continue;
                    _candPos.Add(p);
                }
                catch { }
            }
        }
        catch { }
    }

    private static Material LoadMat(AssetBundle bundle, string name)
    {
        try
        {
            var o = bundle.LoadAsset(name);
            return o == null ? null : o.TryCast<Material>();
        }
        catch (Exception e)
        {
            Trace("[PrismFx] mat " + name + ": " + e.Message);
            return null;
        }
    }

    public void OnDestroy()
    {
        try { PrismForward.PrismFired -= OnPrismFired; } catch { }
        try { if (_painter != null) _painter.Dispose(); }
        catch (Exception e) { Trace("[PrismFx] dispose: " + e.Message); }
        _painter = null;
        _ready = false;
    }

    private static void Trace(string s) => EndlessGuardPlugin.Trace(s);
}
