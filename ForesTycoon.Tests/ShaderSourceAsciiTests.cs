using ForesTycoon.Rendering.OpenGl;
namespace ForesTycoon.Tests;

public class ShaderSourceAsciiTests
{
    // NVIDIA's GLSL compiler rejects any non-ASCII byte, even inside a comment ("unexpected $end").
    [Fact]
    public void SharedForestShaderSourcesAreAscii()
    {
        foreach (var field in typeof(ForesTycoon.OpenGl.OpenGlForestGrowthShader).GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
            if (field.IsLiteral && field.GetValue(null) is string source)
                Assert.Empty(source.Where(c => c >= 128).Select(c => $"{field.Name}: '{c}'"));
    }
}
