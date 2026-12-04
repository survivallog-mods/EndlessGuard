using SurvivalLog.DefenseShared;
using Xunit;

namespace SurvivalLog.EndlessGuard.Tests;

/// <summary>钉住拆分方案 Review Focus ②：囤鼠桃园入口注入的钩子，必须把真实的派生等级行折回基础设备。</summary>
[Collection("ModDevices")]
public class ModDevicesHookTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void DerivedRows_AreRecognizedThroughTheRealHooks(int lv)
    {
        ModDevices.Clear();
        ModDevices.Register(new ModDevices.Def(99005, "eg_arrow_tower.png"));
        ModDevices.BaseCfgOf = DeviceXpMath.BaseCfgOf;
        ModDevices.ExtraDevices = DeviceXpMath.IsTrackedDevice;
        Assert.True(ModDevices.IsModDevice(DeviceXpMath.RowIdFor(99005, lv)));      // 箭塔派生行：悬停放行、被咬、修理都靠它
        Assert.True(ModDevices.IsCandidate(DeviceXpMath.RowIdFor(36001, lv)));      // 官方沙包的派生行：经 ExtraDevices 成为自愈候选
        Assert.False(ModDevices.BiteByAll(DeviceXpMath.RowIdFor(99005, lv)));       // 箭塔不是「被全部僵尸咬」的设备
    }

    [Fact]
    public void RowsOutsideThisMod_AreNotRecognized()
    {
        ModDevices.Clear();
        ModDevices.Register(new ModDevices.Def(99005, "eg_arrow_tower.png"));
        ModDevices.BaseCfgOf = DeviceXpMath.BaseCfgOf;
        ModDevices.ExtraDevices = DeviceXpMath.IsTrackedDevice;
        Assert.False(ModDevices.IsModDevice(99162));       // 红警系列预留的派生行段
        Assert.False(ModDevices.IsCandidate(99162));
        Assert.False(ModDevices.IsCandidate(99006));       // 磁暴线圈归红警防线
    }
}
