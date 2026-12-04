using System;
using System.Runtime.InteropServices;
using SurvivalLog.DefenseShared;
using UnityEngine;

namespace SurvivalLog.EndlessGuard;

/// <summary>悬停弹窗 buff 图标：内嵌 PNG（Resources\，csproj EmbeddedResource）首次取用时解码成 Sprite，存活期间共用一份；
/// 场景切换（退回主菜单等）触发的资源回收会清掉只被托管静态持有的 Sprite，下次取用发现已失效即自动重建；
/// 缺失/解码失败返回 null 并落一条 trace（来源侧跳过该 buff，不画白块），本会话不再重试。换图=替换同名 PNG 重新构建。
/// PNG 解码走 `ImageConversion.LoadImage_Injected`（固定住字节数组后按 `ManagedSpanWrapper{begin,length}` 直调），**不能用公开的
/// `LoadImage`**：本机 interop 自相矛盾（2026-11-29 实机 trace 实证）——`ImageConversionModule.dll` 里 `LoadImage` 的实现按
/// `ref T modreq(InAttribute)` 引用 `ReadOnlySpan&lt;T&gt;.GetPinnableReference()`，而同目录 `Il2Cppmscorlib.dll` 里该方法没有
/// modreq，JIT 抛 "Method not found: Il2CppSystem.ReadOnlySpan`1.GetPinnableReference()"；公开重载（数组/Span）全部汇入这条路径。
/// 第一个参数必须是**原生对象指针 `m_CachedPtr`**，不是 il2cpp 托管指针 `Pointer`：该 icall 走委托直调，官方包装传的是
/// `MarshalledUnityObject.MarshalNotNull(tex)`（即 m_CachedPtr）；传托管指针原生层当 `Texture2D*` 解引用，2026-11-29 实机
/// 直接 AccessViolation 闪退（ErrorLog.log 栈顶 LoadImage_Injected）。</summary>
internal static class HoverIcons
{
    private static Sprite _coilLink;
    private static bool _failed;

    internal static Sprite CoilLink
    {
        get
        {
            if (_failed) return null;
            if (_coilLink != null) return _coilLink;
            try
            {
                var bytes = ModDevices.ReadEmbeddedIcon("SurvivalLog.EndlessGuard.Resources.eg_buff_coil_link.png");
                if (bytes == null)
                {
                    _failed = true;
                    EndlessGuardPlugin.Trace("[Hover] buff icon: 内嵌资源缺失（eg_buff_coil_link.png，查 csproj EmbeddedResource）");
                    return null;
                }
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!LoadPng(tex, bytes))
                {
                    _failed = true;
                    EndlessGuardPlugin.Trace("[Hover] buff icon: PNG 解码失败（eg_buff_coil_link.png）");
                    return null;
                }
                tex.name = "EG_BuffCoilLink";
                var sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                sprite.name = "EG_BuffCoilLink";
                EndlessGuardPlugin.Trace("[Hover] buff icon ok: " + tex.width + "x" + tex.height + " sprite=" + (sprite != null));
                _coilLink = sprite;
            }
            catch (Exception e) { _failed = true; EndlessGuardPlugin.Trace("[Hover] buff icon: " + e.Message); }
            return _coilLink;
        }
    }

    /// <summary>PNG 字节解进 tex：数组固定在内存后按 ManagedSpanWrapper{begin,length} 直调 LoadImage_Injected。该结构体的两个字段只读，
    /// 按已核对的布局（IntPtr begin 在 0、int length 在 8，显式布局）整块写入再读出。</summary>
    private static bool LoadPng(Texture2D tex, byte[] bytes)
    {
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var addr = pin.AddrOfPinnedObject();
            var len = bytes.Length;
            var raw = new byte[System.Runtime.CompilerServices.Unsafe.SizeOf<UnityEngine.Bindings.ManagedSpanWrapper>()];
            MemoryMarshal.Write(raw, ref addr);
            MemoryMarshal.Write(raw.AsSpan(8), ref len);
            var span = MemoryMarshal.Read<UnityEngine.Bindings.ManagedSpanWrapper>(raw);
            var native = tex.m_CachedPtr;
            if (native == IntPtr.Zero)
            {
                EndlessGuardPlugin.Trace("[Hover] buff icon: Texture2D 原生指针为空");
                return false;
            }
            return UnityEngine.ImageConversion.LoadImage_Injected(native, ref span, true);
        }
        finally { pin.Free(); }
    }
}
