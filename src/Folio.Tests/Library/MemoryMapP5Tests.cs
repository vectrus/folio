namespace Folio.Tests.Library;

public class MemoryMapP5Tests
{
    [Fact]
    public void TwoDCamera_LooksStraightAtTheXYPlane()
    {
        string js = File.ReadAllText(Path.Combine(FindMapDir(), "map.js"));
        Assert.Contains("camera.position.set(target.x, target.y, target.z + spherical.radius)", js, StringComparison.Ordinal);
        Assert.DoesNotContain("spherical.phi = 0.08", js, StringComparison.Ordinal);
    }

    [Fact]
    public void Drag_UsesTheStartPosition_SoTurningDoesNotSelect()
    {
        string js = File.ReadAllText(Path.Combine(FindMapDir(), "map.js"));
        Assert.Contains("startX = event.clientX", js, StringComparison.Ordinal);
        Assert.Contains("event.clientX - startX", js, StringComparison.Ordinal);
        Assert.Contains("moved >= 12", js, StringComparison.Ordinal);
    }

    [Fact]
    public void MapPage_KeepsTheContractIds_AndHidesFps()
    {
        string html = File.ReadAllText(Path.Combine(FindMapDir(), "index.html"));
        foreach (string id in new[]
                 {
                     "map", "hover", "legend", "edgeInfo", "fps", "menu", "resetView", "toggleDim",
                     "colorMode", "strength", "edgeSimilar", "edgeDerived", "edgeLinked",
                 })
        {
            Assert.Contains($"id=\"{id}\"", html, StringComparison.Ordinal);
        }

        Assert.Contains("id=\"fps\" hidden", html, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", File.ReadAllText(Path.Combine(FindMapDir(), "map.js")), StringComparison.Ordinal);
    }

    private static string FindMapDir()
    {
        string output = Path.Combine(AppContext.BaseDirectory, "Assets", "memory-map");
        if (Directory.Exists(output))
        {
            return output;
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Folio.App", "Assets", "memory-map"));
    }
}
