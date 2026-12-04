using System;

namespace SurvivalLog.DefenseShared;

/// <summary>公共代码向宿主要东西的唯一入口，各 mod 在 Load() 最前面赋值。</summary>
internal static class DefenseHost
{
    internal static Action<string> Trace;
    internal static Func<string> SlotKey;
}
