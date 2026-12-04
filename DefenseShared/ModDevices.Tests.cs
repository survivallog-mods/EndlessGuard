using System.Linq;
using Xunit;

namespace SurvivalLog.DefenseShared.Tests;

/// <summary>设备登记表的契约测试；两个 mod 的测试工程链接同一份。</summary>
[Collection("ModDevices")]
public class ModDevicesTests
{
    private static readonly ModDevices.Def Arrow = new(99005, "eg_arrow_tower.png");
    private static readonly ModDevices.Def Coil = new(99006, "eg_tesla_coil.png", biteByAll: true);
    private static readonly ModDevices.Def Prism = new(99007, "eg_prism_tower.png", biteByAll: true);

    [Fact]
    public void UnregisteredId_IsNotAModDevice()
    {
        ModDevices.Clear();
        Assert.Empty(ModDevices.All);
        Assert.False(ModDevices.IsModDevice(99006));
        Assert.False(ModDevices.IsCandidate(99006));
        Assert.False(ModDevices.BiteByAll(99006));
    }

    [Fact]
    public void RegisteredDevices_AreRecognized()
    {
        ModDevices.Clear();
        ModDevices.Register(Coil);
        ModDevices.Register(Prism);
        ModDevices.Register(Arrow);
        Assert.Equal(3, ModDevices.All.Count);
        Assert.True(ModDevices.IsModDevice(99006));
        Assert.True(ModDevices.IsModDevice(99007));
        Assert.True(ModDevices.IsModDevice(99005));
        Assert.False(ModDevices.IsModDevice(36001));
        Assert.True(ModDevices.BiteByAll(99006));
        Assert.True(ModDevices.BiteByAll(99007));
        Assert.False(ModDevices.BiteByAll(99005));
    }

    [Fact]
    public void DuplicateRegistration_IsIgnored()
    {
        ModDevices.Clear();
        ModDevices.Register(Coil);
        ModDevices.Register(new ModDevices.Def(99006, "other.png"));
        Assert.Single(ModDevices.All);
    }

    [Fact]
    public void BaseCfgOfHook_FoldsDerivedRowsIntoBaseDevice()
    {
        ModDevices.Clear();
        ModDevices.Register(Arrow);
        ModDevices.BaseCfgOf = cfgId => cfgId == 99152 ? 99005 : cfgId;
        Assert.True(ModDevices.IsModDevice(99152));
        Assert.False(ModDevices.IsModDevice(99162));
    }

    [Fact]
    public void ExtraDevicesHook_AddsCandidatesOutsideRegistry()
    {
        ModDevices.Clear();
        ModDevices.Register(Coil);
        ModDevices.ExtraDevices = cfgId => cfgId == 36001;
        Assert.True(ModDevices.IsCandidate(36001));
        Assert.False(ModDevices.IsModDevice(36001));
        Assert.False(ModDevices.BiteByAll(36001));
    }

    [Fact]
    public void Clear_ResetsHooks()
    {
        ModDevices.Clear();
        ModDevices.BaseCfgOf = _ => 99005;
        ModDevices.ExtraDevices = _ => true;
        ModDevices.Clear();
        Assert.False(ModDevices.IsCandidate(36001));
        Assert.False(ModDevices.IsModDevice(99152));
    }

    [Fact]
    public void DefIconResource_FollowsAssemblyName()
    {
        Assert.Equal(typeof(ModDevices).Assembly.GetName().Name + ".Resources.eg_tesla_coil.png", Coil.IconResource);
        Assert.Equal("../../Res/Icon/eg_tesla_coil.png", Coil.IconWeb);
    }
}
