using ODataBridge.Cli;

namespace ODataBridge.Tests;

public sealed class ToolInfoTests
{
    [Fact]
    public void Exposes_expected_tool_metadata()
    {
        Assert.Equal("ODataBridge", ToolInfo.Name);
        Assert.Equal("odatabridge", ToolInfo.CommandName);
    }
}
