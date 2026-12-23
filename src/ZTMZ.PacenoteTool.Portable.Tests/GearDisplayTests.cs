using Neo.IronLua;
using Xunit;

public class GearDisplayTests
{
    [Fact]
    public void DashboardDistinguishesTenthGearFromLegacyReverse()
    {
        using var lua = new Lua();
        var env = lua.CreateEnvironment();
        env.DoChunk(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "commonfunc.lua")), "commonfunc.lua");
        Assert.Equal("R", env.CallMember("getGear", -1, 10)[0]);
        Assert.Equal("R", env.CallMember("getGear", 10, 6)[0]);
        Assert.Equal("10", env.CallMember("getGear", 10, 10)[0]);
        Assert.Equal("11", env.CallMember("getGear", 11, 12)[0]);
        Assert.Equal("3", env.CallMember("getGear", 3)[0]);
    }
}
