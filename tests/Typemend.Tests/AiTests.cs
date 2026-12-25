using System.Net;
using System.Text;
using Typemend.Core;
using Xunit;

public class AiTests
{
    [Fact]
    public void CorrectionBecomesIssuesThatRebuildIt()
    {
        var original = "i has a meeting tomorow, ami jabo na";
        var corrected = "I have a meeting tomorrow, ami jabo na";
        var issues = AiGrammar.IssuesFromCorrection(original, corrected);
        Assert.Equal(3, issues.Count);
        Assert.Equal(corrected, Corrector.Apply(original, issues).Text);
        Assert.All(issues, i => Assert.Equal(original.Substring(i.Offset, i.Length), i.Original));
    }

    [Fact]
    public void UnchangedOrWhitespaceOnlyGivesNoIssues()
    {
        Assert.Empty(AiGrammar.IssuesFromCorrection("  All good here.\n", "All good here."));
    }

    [Fact]
    public void MergeKeepsLanguageToolAndAddsNonOverlappingAi()
    {
        var text = "i has a apple";
        var lt = new[] { new Issue { Offset = 0, Length = 1, Original = "i", Suggestions = new[] { "I" } } };
        var ai = AiGrammar.IssuesFromCorrection(text, "I have an apple");
        var merged = AiGrammar.Merge(text, lt, ai);
        Assert.Equal("I have an apple", Corrector.Apply(text, merged).Text);
    }

    [Fact]
    public void MergeKeepsLanguageToolFixesAwayFromTheAiOnes()
    {
        var text = "teh cat is here and he are late";
        var lt = new[] { new Issue { Offset = 0, Length = 3, Original = "teh", Suggestions = new[] { "the" } } };
        var ai = AiGrammar.IssuesFromCorrection(text, "teh cat is here and he is late");
        Assert.Equal("the cat is here and he is late", Corrector.Apply(text, AiGrammar.Merge(text, lt, ai)).Text);
    }

    [Fact]
    public void MergePrefersTheAiWhereBothFixNeighbouringWords()
    {
        var text = "He don't know what he are doing";
        var lt = new[] { new Issue { Offset = 19, Length = 2, Original = "he", Suggestions = new[] { "he's" } } };
        var ai = AiGrammar.IssuesFromCorrection(text, "He doesn't know what he is doing");
        Assert.Equal("He doesn't know what he is doing", Corrector.Apply(text, AiGrammar.Merge(text, lt, ai)).Text);
    }

    [Fact]
    public void CleanStripsMarkupTheModelAdds()
    {
        Assert.Equal("I have an apple and he doesn't know it", AiPrompts.Clean("<i>I have an apple and he doesn't know it</i>"));
        Assert.Equal("i have an apple and he don't know it", AiPrompts.Clean("I>i have an apple and he don't know it</i>"));
    }

    [Fact]
    public void CleanStripsThinkingAndWrappers()
    {
        Assert.Equal("Hello there.", AiPrompts.Clean("<think>reasoning...</think>\n<text>\nHello there.\n</text>"));
        Assert.Equal("Hi.", AiPrompts.Clean("```\nHi.\n```"));
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public string? LastBody;
        public string? LastAuth;
        public Uri? LastUri;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUri = request.RequestUri;
            LastAuth = request.Headers.Authorization?.ToString();
            LastBody = await request.Content!.ReadAsStringAsync(ct);
            var json = """{"choices":[{"message":{"role":"assistant","content":"<think>hm</think>He doesn't know."}}]}""";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    [Fact]
    public async Task OpenAiCompatibleRequestAndResponse()
    {
        var fake = new FakeServer();
        var ai = AiProviders.Create(AiProviderKind.OpenRouter, null, "some/model", "sk-test", fake)!;
        var result = await ai.RewriteAsync("he dont know.", RewriteStyle.Fix);
        Assert.Equal("He doesn't know.", result);
        Assert.Equal("https://openrouter.ai/api/v1/chat/completions", fake.LastUri!.ToString());
        Assert.Equal("Bearer sk-test", fake.LastAuth);
        Assert.Contains("\"model\":\"some/model\"", fake.LastBody);
        Assert.Contains("he dont know.", fake.LastBody);
    }

    [Fact]
    public void ProvidersNeedWhatTheyNeed()
    {
        Assert.Null(AiProviders.Create(AiProviderKind.None, null, null, null));
        Assert.Null(AiProviders.Create(AiProviderKind.OpenAI, null, "m", null));      // no key
        Assert.Null(AiProviders.Create(AiProviderKind.OpenAI, null, null, "k"));      // no model
        Assert.NotNull(AiProviders.Create(AiProviderKind.Ollama, null, null, null));  // local default model
        Assert.IsType<ClaudeRewriter>(AiProviders.Create(AiProviderKind.Claude, null, null, "k"));
    }
}

public class ContinuationTests
{
    [Theory]
    [InlineData("I will send you the", "file tomorrow morning.", " file tomorrow morning.")]
    [InlineData("I will send you the ", "file tomorrow.", "file tomorrow.")]
    [InlineData("see you at the", "at the train station", " train station")]
    [InlineData("Thanks a lot", "\"for everything!\"", " for everything!")]
    [InlineData("send me the link", "to", "")]
    [InlineData("All done.", "", "")]
    [InlineData("ok", "<think>x</think>sounds good\nmore", " sounds good")]
    public void CleansContinuation(string typed, string raw, string expected) =>
        Assert.Equal(expected, AiPrompts.CleanContinuation(typed, raw));
}

public class OllamaNativeTests
{
    private sealed class Capture : HttpMessageHandler
    {
        public string? Url, Body;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Url = r.RequestUri!.ToString(); Body = await r.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            { Content = new StringContent("{\"message\":{\"role\":\"assistant\",\"content\":\"link to the notes?\"}}") };
        }
    }

    [Fact]
    public async Task UsesNativeApiWithKeepAlive()
    {
        var h = new Capture();
        var ai = new OpenAiCompatibleRewriter("http://localhost:11434/v1", "llama3.2:3b", null, h);
        Assert.True(ai.IsOllama);
        Assert.Equal(" link to the notes?", await ai.ContinueAsync("Can you send me the"));
        Assert.Equal("http://127.0.0.1:11434/api/chat", h.Url);
        Assert.Contains("\"keep_alive\":\"30m\"", h.Body);
        Assert.Contains("\"num_predict\":24", h.Body);
    }

    [Fact]
    public void TailKeepsEndOfLongText()
    {
        var t = string.Join(' ', Enumerable.Repeat("word", 200)) + " final bit";
        var tail = AiPrompts.TailForPrediction(t);
        Assert.True(tail.Length <= 240);
        Assert.EndsWith("final bit", tail);
    }
}
