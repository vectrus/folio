using Folio.App.Ingest;

namespace Folio.Tests.Ingest;

public class YouTubeUrlParserTests
{
    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtube.com/watch?v=dQw4w9WgXcQ&t=30s", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=10", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/embed/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    [InlineData("dQw4w9WgXcQ", "dQw4w9WgXcQ")]
    public void TryParseVideoId_ExtractsId(string input, string expected)
    {
        Assert.True(YouTubeUrlParser.TryParseVideoId(input, out string id));
        Assert.Equal(expected, id);
    }

    [Theory]
    [InlineData("https://vimeo.com/12345")]
    [InlineData("https://example.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("not-a-url")]
    public void TryParseVideoId_RejectsNonYouTube(string input)
    {
        Assert.False(YouTubeUrlParser.TryParseVideoId(input, out _));
    }
}
