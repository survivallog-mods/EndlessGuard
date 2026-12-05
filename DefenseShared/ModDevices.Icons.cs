using System;
using System.Collections.Generic;
using System.IO;

namespace SurvivalLog.DefenseShared;

internal static partial class ModDevices
{
    private static readonly Dictionary<int, bool> IconReady = new();

    /// <summary>把设备的内嵌图标写到 WebUI\Res\Icon\，返回 WebUI 相对路径；游戏目录契约不成立、内嵌资源缺失、
    /// 写入失败都返回 null（调用方退占位图标）。成败均本会话定版，不反复重试刷盘。</summary>
    internal static string EnsureIcon(Def d)
    {
        if (IconReady.TryGetValue(d.Id, out var ready)) return ready ? d.IconWeb : null;
        var ok = false;
        try
        {
            var root = Path.GetFullPath(Path.Combine(BepInEx.Paths.BepInExRootPath, ".."));   // BepInEx 上溯一级=游戏根
            var resDir = Path.Combine(root, "SurvivalLog_Data", "StreamingAssets", "WebUI", "Res");
            if (!Directory.Exists(resDir))
                DefenseHost.Trace?.Invoke("[Device] icon: WebUI/Res 目录不存在（" + resDir + "），" + d.IconFile + " 用占位图标");
            else
            {
                Directory.CreateDirectory(Path.Combine(resDir, "Icon"));   // 只在已验证的 Res 下补子目录
                var target = Path.Combine(resDir, "Icon", d.IconFile);
                var bytes = ReadEmbeddedIcon(d.IconResource);
                if (bytes == null)
                    DefenseHost.Trace?.Invoke("[Device] icon: 内嵌资源缺失（" + d.IconResource + "，查 csproj EmbeddedResource）");
                else
                {
                    var fi = new FileInfo(target);
                    if (!fi.Exists || fi.Length != bytes.Length)             // 缺失或过期才写；一致则零写入
                    {
                        var tmp = target + ".tmp";
                        File.WriteAllBytes(tmp, bytes);
                        File.Move(tmp, target, true);
                        DefenseHost.Trace?.Invoke("[Device] icon file written: " + target + " (" + bytes.Length + " bytes)");
                    }
                    ok = true;
                }
            }
        }
        catch (Exception e) { DefenseHost.Trace?.Invoke("[Device] icon: 落盘失败（" + e.Message + "）"); }
        IconReady[d.Id] = ok;
        return ok ? d.IconWeb : null;
    }

    internal static byte[] ReadEmbeddedIcon(string resourceName)
    {
        try
        {
            using var s = typeof(ModDevices).Assembly.GetManifestResourceStream(resourceName);
            if (s == null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        catch { return null; }
    }
}
