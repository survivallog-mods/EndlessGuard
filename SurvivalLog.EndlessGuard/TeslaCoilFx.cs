using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using GameCore.HotUpdate.Battle.Show;
using SurvivalLog.ModShared;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SurvivalLog.EndlessGuard;

/// <summary>
/// 磁暴线圈特效组件（挂模型根）：扫目标 / 取丧尸躯干中心 / 状态机 / 与设备真实开火对拍。
/// 形态绘制全部委托 TeslaFxPainter（与离线自测共用源码，改外观只动 ModShared）。
/// 节奏：待机=贴环电弧持续跳，射程内有目标则加强（警戒）；只在收到本塔的 CoilFired（与伤害同帧）时放电。
/// 链电路径=TeslaFxGeo.Chain：只走本次开火实际掉血的丧尸（DeviceXpRuntime.CoilFired），由近到远逐只串联，最多 5 只——
/// 特效范围与攻击范围因此恒等；待机警戒的索敌半径读配置行射程（与官方 FireDevice 同口径：逻辑坐标水平距离）。
/// </summary>
internal sealed class TeslaCoilFx : MonoBehaviour
{
    private const float DefaultRange = 6.0f;    // 配置行读不到时的兜底（=TeslaCoil.InjectTower 的 AttackRange）
    private const float FireTime = 0.35f;
    private const float CooldownTime = 0.25f;

    private enum FxState { Idle, Fire, Cooldown }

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
                    var td = BaseSingleton<ConfigManager>.Instance?.FindTowerDevice(TeslaCoil.Id);
                    if (td != null && td.AttackRange > 0f) _range = td.AttackRange;
                }
                catch { }
            }
            return _range;
        }
    }

    private Transform _model;
    private TeslaFxPainter _painter;
    private FxState _state = FxState.Idle;
    private float _stateT, _scanTimer, _idleTimer, _t, _ft, _seed, _alert;
    private readonly List<Vector3> _candPos = new();
    private readonly List<Vector3> _hits = new();
    private readonly List<Vector3> _chain = new();
    private bool _syncFire, _ready;
    private int _errCount;

    /// <summary>丧尸 instanceId → 躯干中心相对逻辑位置的高度（同类丧尸身高一致，量一次缓存）。</summary>
    private static readonly Dictionary<long, float> BodyOffset = new();

    public TeslaCoilFx(IntPtr p) : base(p) { }
    public TeslaCoilFx() { }

    public void Init(AssetBundle bundle, GameObject model)
    {
        try
        {
            _model = model.transform;
            var band = LoadMat(bundle, "Assets/TeslaCoilBundle/Fx_BoltBlue.mat");
            var glow = LoadMat(bundle, "Assets/TeslaCoilBundle/Fx_BoltGlow.mat");
            var core = LoadMat(bundle, "Assets/TeslaCoilBundle/Fx_BoltCore.mat");
            var disc = LoadMat(bundle, "Assets/TeslaCoilBundle/Fx_Disc.mat");
            if (band == null || glow == null || core == null || disc == null)
            {
                Trace("[TeslaFx] FAIL 特效材质缺失 band=" + (band != null) + " glow=" + (glow != null)
                      + " core=" + (core != null) + " disc=" + (disc != null));
                return;
            }
            _painter = new TeslaFxPainter(_model, band, core, glow, disc);
            DeviceXpRuntime.CoilFired += OnCoilFired;
            _painter.Hide();
            _ready = true;
            Trace("[TeslaFx] init ok pos=" + _model.position + " scale=" + _model.lossyScale.y);
        }
        catch (Exception e) { Trace("[TeslaFx] init: " + e.Message); }
    }

    private void Update()
    {
        if (!_ready) return;
        try
        {
            var dt = Time.deltaTime;              // 缩放时间：放电节奏随暂停冻结
            var udt = Time.unscaledDeltaTime;     // 待机电弧用真实时间：暂停时也持续跳（冻帧的闪电像根铁丝）
            _t += udt;
            _ft += dt;
            _stateT += dt;
            _scanTimer -= dt;
            if (_scanTimer <= 0f)
            {
                _scanTimer = 0.3f;
                Scan();
            }
            _alert += ((_candPos.Count > 0 ? 1f : 0f) - _alert) * Mathf.Clamp01(udt * 6f);

            // 只跟设备真实开火（与伤害同帧，链电已在事件里按实际受击清单建好）；冷却期的事件丢弃（设备间隔 2.2s 远大于整轮 0.6s）
            if (_syncFire && _state != FxState.Fire) Enter(FxState.Fire);
            _syncFire = false;

            switch (_state)
            {
                case FxState.Fire:
                    _painter.DrawFire(_chain, (int)(_ft / 0.04f), _t, Mathf.Clamp01(_stateT / 0.05f));
                    if (_stateT >= FireTime) Enter(FxState.Cooldown);
                    break;
                case FxState.Cooldown:
                    _painter.DrawFire(_chain, (int)(_ft / 0.04f), _t, Mathf.Clamp01(1f - _stateT / CooldownTime));
                    if (_stateT >= CooldownTime) Enter(FxState.Idle);
                    break;
                default:
                    _idleTimer -= udt;
                    if (_idleTimer <= 0f)
                    {
                        _idleTimer = 0.05f;      // 20Hz 重抖形
                        _seed++;
                        _painter.DrawIdle((int)_seed, _t, _alert);
                    }
                    break;
            }
        }
        catch (Exception e)
        {
            if (_errCount++ < 5) Trace("[TeslaFx] update: " + e.Message);
        }
    }

    private void Enter(FxState s)
    {
        _state = s;
        _stateT = 0f;
        if (s == FxState.Idle) _idleTimer = 0f;    // 回待机立即画，不留空窗
    }

    /// <summary>只认本塔（该家具的 show 模型=本组件所在模型）：受击点=官方本次开火实际掉血的丧尸，取掉血瞬间的逻辑位置 + 躯干高。
    /// 位置在事件回调里立刻取齐（清单是逻辑侧复用的缓冲，下次开火即清）。</summary>
    private void OnCoilFired(long furnitureId, IReadOnlyList<long> ids, IReadOnlyList<Vector3> pos)
    {
        try
        {
            if (_model == null || !_ready || ids == null || pos == null || ids.Count == 0) return;
            if (!IsOwnModel(furnitureId)) return;
            _hits.Clear();
            for (var i = 0; i < ids.Count && i < pos.Count; i++)
            {
                var p = pos[i];
                _hits.Add(p + Vector3.up * BodyHeightOf(ids[i], p));
            }
            _chain.Clear();
            _chain.AddRange(TeslaFxGeo.Chain(_hits, _model.position, null, float.MaxValue, TeslaFxPainter.MaxChain));
            _syncFire = _chain.Count > 0;
        }
        catch (Exception e) { if (_errCount++ < 5) Trace("[TeslaFx] fired: " + e.Message); }
    }

    /// <summary>家具 show 模型是否就是本组件所在的模型根（按模型实例比对，相邻线圈不会串台；模型解析不到退回位姿比对）。</summary>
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

    private static Vector3? OwnLogicPos(long furnitureId)
    {
        try
        {
            var a = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAgent(furnitureId);
            var dict = a != null ? a.agentComponentDictionary : null;
            if (dict == null) return null;
            var tc = dict.TryGetValue(Il2CppType.From(typeof(TransformComponent)), out var raw) ? raw?.TryCast<TransformComponent>() : null;
            return tc != null ? tc.Position : (Vector3?)null;
        }
        catch { return null; }
    }

    /// <summary>配置行射程内的活丧尸 → 待机警戒候选（躯干中心）；只影响待机电弧强弱，不参与放电落点。</summary>
    private void Scan()
    {
        _candPos.Clear();
        try
        {
            if (!BaseSingleton<BattleLogicWorld>.IsInstanceCreated) return;
            var all = BaseSingleton<BattleLogicWorld>.Instance?._AgentManager?.GetAllAgent();
            if (all == null) return;
            for (var i = 0; i < all.Count; i++)
            {
                try
                {
                    var a = all[i];
                    if (a == null || a.IsDead) continue;
                    var z = a.TryCast<Zombie>();
                    if (z == null) continue;
                    AddCandidate(z);
                }
                catch { }
            }
        }
        catch { }
    }

    private void AddCandidate(Zombie z)
    {
        var tc = GetComp<TransformComponent>(z);
        if (tc == null) return;
        var pos = tc.Position;
        long id = 0;
        try { id = z.InstanceId; } catch { }
        var p = pos + Vector3.up * BodyHeightOf(id, pos);
        var o = _model.position;
        var dx = p.x - o.x;
        var dz = p.z - o.z;
        var range = SearchRange;
        if (dx * dx + dz * dz > range * range) return;
        _candPos.Add(p);
    }

    /// <summary>躯干中心高度=模型 Renderer 包围盒中心 − 逻辑位置；取不到模型时按 0.9m。
    /// 闪电落点用这个值，保证链电穿躯干而不是从头顶连过去。按丧尸 instanceId 缓存——受击即死的丧尸模型已回收，靠缓存值落点。
    /// internal static：光棱塔（PrismForward）复用同一份缓存与量法。</summary>
    internal static float BodyHeightOf(long id, Vector3 pos)
    {
        if (id != 0 && BodyOffset.TryGetValue(id, out var cached)) return cached;
        var off = 0.9f;
        try
        {
            var amm = BaseSingleton<BattleShowWorld>.Instance?._AgentModelManager;
            AgentModel m = null;
            if (amm != null)
            {
                try { m = amm.GetAgentModelByLogicInstanceId(id); } catch { }
                if (m == null) try { m = amm.GetAgentModel(id); } catch { }
            }
            var obj = m != null ? m.Obj : null;
            if (obj != null)
            {
                var rs = obj.GetComponentsInChildren<Renderer>();
                var has = false;
                var b = new Bounds();
                for (var i = 0; i < rs.Length; i++)
                {
                    var r = rs[i];
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    if (has) b.Encapsulate(r.bounds);
                    else { b = r.bounds; has = true; }
                }
                if (has && b.size.y > 0.2f)
                    off = Mathf.Clamp(b.center.y - pos.y, 0.25f, 1.5f);
            }
        }
        catch { }
        if (id != 0)
        {
            if (BodyOffset.Count > 512) BodyOffset.Clear();
            BodyOffset[id] = off;
        }
        return off;
    }

    /// <summary>组件按 Type 索引直达（internal：光棱塔 PrismForward 复用）。</summary>
    internal static T GetComp<T>(BaseAgent a) where T : BaseEntity
    {
        try
        {
            var dict = a != null ? a.agentComponentDictionary : null;
            if (dict == null) return null;
            return dict.TryGetValue(Il2CppType.From(typeof(T)), out var raw) ? raw?.TryCast<T>() : null;
        }
        catch { return null; }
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
            Trace("[TeslaFx] mat " + name + ": " + e.Message);
            return null;
        }
    }

    private void OnDestroy()
    {
        try { DeviceXpRuntime.CoilFired -= OnCoilFired; } catch { }
        try { if (_painter != null) _painter.Dispose(); }
        catch (Exception e) { Trace("[TeslaFx] dispose: " + e.Message); }
        _painter = null;
        _ready = false;
    }

    private static void Trace(string s) => EndlessGuardPlugin.Trace(s);
}
