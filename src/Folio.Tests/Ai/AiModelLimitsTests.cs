using Folio.App;
using Folio.App.Ai;

namespace Folio.Tests.Ai;

public class AiModelLimitsTests
{
    [Theory]
    [InlineData("gpt-4o", 16_384)]
    [InlineData("gpt-4o-mini", 16_384)]
    [InlineData("chatgpt-4o-latest", 16_384)]
    [InlineData("gpt-4o-2024-05-13", 4_096)]
    [InlineData("gpt-4-turbo", 4_096)]
    [InlineData("gpt-4.1", 32_768)]
    [InlineData("o1", 100_000)]
    [InlineData("o1-mini", 65_536)]
    public void OpenAi_caps_match_known_models(string model, int expectedCap)
    {
        Assert.Equal(expectedCap, AiModelLimits.GetMaxOutputTokensCap(AiProvider.OpenAi, model));
    }

    [Theory]
    [InlineData("claude-3-5-sonnet", 8_192)]
    [InlineData("claude-3-5-sonnet-20241022", 8_192)]
    [InlineData("claude-3-opus-20240229", 4_096)]
    [InlineData("claude-sonnet-4-5", 64_000)]
    [InlineData("claude-sonnet-5-5", 128_000)]
    public void Anthropic_caps_match_known_models(string model, int expectedCap)
    {
        Assert.Equal(expectedCap, AiModelLimits.GetMaxOutputTokensCap(AiProvider.Anthropic, model));
    }

    [Fact]
    public void Clamp_reduces_32768_for_gpt4o()
    {
        int clamped = AiModelLimits.ClampOutputTokens(AiProvider.OpenAi, "gpt-4o", 32_768);
        Assert.Equal(16_384, clamped);
    }

    [Fact]
    public void Clamp_preserves_32768_for_modern_sonnet()
    {
        int clamped = AiModelLimits.ClampOutputTokens(AiProvider.Anthropic, "claude-sonnet-5-5", 32_768);
        Assert.Equal(32_768, clamped);
    }

    [Fact]
    public void Clamp_reduces_for_claude_3_5()
    {
        int clamped = AiModelLimits.ClampOutputTokens(AiProvider.Anthropic, "claude-3-5-sonnet", 32_768);
        Assert.Equal(8_192, clamped);
    }

    [Fact]
    public void Compatibility_warns_when_shared_max_exceeds_openai()
    {
        string? warning = AiModelLimits.DescribeOutputTokenCompatibility(
            AiProvider.Anthropic,
            "claude-sonnet-5-5",
            AiProvider.OpenAi,
            "gpt-4o",
            32_768);

        Assert.NotNull(warning);
        Assert.Contains("Model B", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("16,384", warning);
        Assert.Contains("clamped", warning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Compatibility_silent_when_within_both_caps()
    {
        string? warning = AiModelLimits.DescribeOutputTokenCompatibility(
            AiProvider.Anthropic,
            "claude-sonnet-5-5",
            AiProvider.OpenAi,
            "gpt-4o",
            8_192);

        Assert.Null(warning);
    }

    [Fact]
    public void AppSettings_ClampMaxOutputTokensFor_uses_model_cap()
    {
        var settings = new AppSettings { MaxOutputTokens = 32_768 };
        Assert.Equal(16_384, settings.ClampMaxOutputTokensFor(AiProvider.OpenAi, "gpt-4o"));
        Assert.Equal(32_768, settings.ClampMaxOutputTokensFor(AiProvider.Anthropic, "claude-sonnet-5-5"));
    }
}
