using GrammarFix.Core;
using Xunit;

/// <summary>Runs only when a LanguageTool server is reachable at GRAMMARFIX_LT_URL (e.g. http://127.0.0.1:8081).</summary>
public class LiveLanguageToolTests
{
    private static readonly string? Url = Environment.GetEnvironmentVariable("GRAMMARFIX_LT_URL");

    [Fact]
    public async Task FixesTypicalChatMessage()
    {
        if (Url is null) return;
        using var lt = new LanguageToolClient(Url);
        Assert.True(await lt.IsAliveAsync());

        var text = "i has a apple and teh dog are happy 😀 , isnt it?";
        var result = await lt.CheckAsync(text, "auto");
        var fixedText = Corrector.Apply(text, result.Issues).Text;

        Assert.StartsWith("en", result.LanguageCode);
        Assert.Contains("I have", fixedText);
        Assert.Contains("the dog", fixedText);
        Assert.Contains("an apple", fixedText);
        Assert.Contains("😀", fixedText);
    }

    [Fact]
    public async Task CleanTextHasNoIssues()
    {
        if (Url is null) return;
        using var lt = new LanguageToolClient(Url);
        var result = await lt.CheckAsync("I will see you tomorrow at the station.", "en-US");
        Assert.Empty(result.Issues);
    }

    [Fact]
    public async Task UnsupportedMotherTongueIsIgnored()
    {
        if (Url is null) return;
        using var lt = new LanguageToolClient(Url);
        var result = await lt.CheckAsync("i has a apple", "auto", motherTongue: "bn", picky: true);
        Assert.Equal(3, result.Issues.Count);
    }

    [Theory]
    [InlineData("hej bro, du ar bra")]
    [InlineData("ok i will go tmrw")]
    [InlineData("ami valo achi, tumi?")]
    public async Task ShortChatFallsBackToEnglish(string text)
    {
        if (Url is null) return;
        using var lt = new LanguageToolClient(Url);
        var result = await lt.CheckAsync(text, "auto");
        Assert.StartsWith("en", result.LanguageCode);
    }

    [Fact]
    public async Task UnreachableServerGivesFriendlyError()
    {
        using var lt = new LanguageToolClient("http://127.0.0.1:9");
        Assert.False(await lt.IsAliveAsync());
        var e = await Assert.ThrowsAsync<LanguageToolException>(() => lt.CheckAsync("hello"));
        Assert.Contains("Can't reach", e.Message);
    }
}
