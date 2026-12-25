using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Typemend.Core;

public enum RewriteStyle { Fix, Polite, Shorter, Formal, Casual }

/// <summary>Any AI model that can rewrite a piece of text.</summary>
public interface IAiRewriter
{
    Task<string> RewriteAsync(string text, RewriteStyle style, CancellationToken ct = default);

    /// <summary>Predicts how the writer will continue. Returns "" when there's nothing sensible to add.</summary>
    Task<string> ContinueAsync(string text, CancellationToken ct = default);
}

public enum AiProviderKind { None, Ollama, LmStudio, Claude, OpenAI, Gemini, OpenRouter, Groq, Custom }

/// <summary>A provider choice in Settings, with sensible defaults.</summary>
public sealed record AiPreset(AiProviderKind Kind, string Label, string BaseUrl, string DefaultModel, bool NeedsKey, bool Local);

public static class AiProviders
{
    // Cloud model names change often, so only defaults we can stand behind are filled in; the user types the rest.
    public static readonly AiPreset[] All =
    {
        new(AiProviderKind.None, "Off", "", "", false, true),
        new(AiProviderKind.Ollama, "Ollama (local, free)", "http://127.0.0.1:11434/v1", "llama3.2:3b", false, true),
        new(AiProviderKind.LmStudio, "LM Studio (local, free)", "http://127.0.0.1:1234/v1", "", false, true),
        new(AiProviderKind.Claude, "Claude (Anthropic API key)", "", ClaudeRewriter.DefaultModel, true, false),
        new(AiProviderKind.OpenAI, "OpenAI (API key)", "https://api.openai.com/v1", "", true, false),
        new(AiProviderKind.Gemini, "Google Gemini (API key)", "https://generativelanguage.googleapis.com/v1beta/openai", "", true, false),
        new(AiProviderKind.OpenRouter, "OpenRouter (API key, many models)", "https://openrouter.ai/api/v1", "", true, false),
        new(AiProviderKind.Groq, "Groq (API key)", "https://api.groq.com/openai/v1", "", true, false),
        new(AiProviderKind.Custom, "Other OpenAI-compatible server", "", "", false, false),
    };

    public static AiPreset Get(AiProviderKind kind) => All.First(p => p.Kind == kind);

    /// <summary>Builds the rewriter for the chosen provider, or null if AI is off or not configured.</summary>
    public static IAiRewriter? Create(AiProviderKind kind, string? baseUrl, string? model, string? apiKey,
        HttpMessageHandler? handler = null)
    {
        if (kind == AiProviderKind.None) return null;
        var preset = Get(kind);
        if (preset.NeedsKey && string.IsNullOrWhiteSpace(apiKey)) return null;
        var m = string.IsNullOrWhiteSpace(model) ? preset.DefaultModel : model.Trim();
        if (kind == AiProviderKind.Claude) return new ClaudeRewriter(apiKey!, m);
        var url = string.IsNullOrWhiteSpace(baseUrl) ? preset.BaseUrl : baseUrl.Trim();
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(m)) return null;
        return new OpenAiCompatibleRewriter(url, m, apiKey, handler);
    }
}

/// <summary>Shared prompt text so every provider behaves the same.</summary>
public static partial class AiPrompts
{
    public const string System =
        "You are a writing assistant built into a desktop grammar checker. The user selected a piece of text " +
        "they are about to send (often a chat message or an email). Rewrite it as instructed. Keep the writer's " +
        "meaning, language, voice, emoji, names, links and line breaks. Do not add greetings, sign-offs, quotes, " +
        "explanations or notes. Reply with the rewritten text only.";

    public static string Instruction(RewriteStyle style) => style switch
    {
        RewriteStyle.Fix => "Fix grammar, spelling and punctuation mistakes only. Change as little as possible. " +
                            "If there are no mistakes, return the text exactly as it is.",
        RewriteStyle.Polite => "Make it sound more polite and friendly, keeping it about the same length.",
        RewriteStyle.Shorter => "Make it shorter and clearer without losing anything important.",
        RewriteStyle.Formal => "Make it more formal and professional.",
        RewriteStyle.Casual => "Make it sound more casual and natural, like a friendly chat message.",
        _ => "Fix grammar, spelling and punctuation mistakes only.",
    };

    public static string User(string text, RewriteStyle style) => $"{Instruction(style)}\n\n<text>\n{text}\n</text>";

    public const string ContinueSystem =
        "You are the autocomplete in a desktop writing assistant, like a phone keyboard's next-words suggestion. " +
        "Given the start of a message the user is typing, predict the words they will most likely type next, " +
        "in the same language, tone and style. Complete the current sentence: suggest 3 to 8 words, ending at a natural break " +
        "(usually the end of the sentence, with its punctuation). " +
        "Example: for 'Can you send me the' reply 'link to the meeting notes?'. For 'I will be late because' reply 'the traffic is really bad today.' " +
        "Reply with only the words to append (no quotes, no explanation, do not repeat the given text). " +
        "If the message already looks finished, reply with nothing.";

    public static string ContinueUser(string text) => $"<typed>{text}</typed>";

    /// <summary>Only the last couple of sentences matter for predicting the next words; sending less is faster.</summary>
    public static string TailForPrediction(string text, int maxChars = 240)
    {
        if (text.Length <= maxChars) return text;
        var tail = text[^maxChars..];
        int space = tail.IndexOf(' ');
        return space > 0 && space < 40 ? tail[(space + 1)..] : tail;
    }

    /// <summary>Tidies a predicted continuation so it can be appended directly after <paramref name="typed"/>.</summary>
    public static string CleanContinuation(string typed, string raw)
    {
        var s = Thinking().Replace(raw ?? "", "").Replace("<typed>", "").Replace("</typed>", "").Trim().Trim('"', '“', '”');
        s = s.Split('\n')[0].Trim();
        if (s.Length == 0) return "";
        // Some models repeat the end of what was typed; drop the overlap.
        var tail = typed.TrimEnd();
        for (int n = Math.Min(tail.Length, s.Length); n >= 3; n--)
            if (s.StartsWith(tail[^n..], StringComparison.OrdinalIgnoreCase)) { s = s[n..].TrimStart(); break; }
        if (s.Length == 0) return "";
        var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 10) s = string.Join(' ', words.Take(10));
        if (words.Length < 2) return ""; // a single word isn't worth a Tab
        bool needsSpace = typed.Length > 0 && !char.IsWhiteSpace(typed[^1]) && !".,!?;:)".Contains(s[0]);
        return (needsSpace ? " " : "") + s;
    }

    [GeneratedRegex(@"</?[A-Za-z][A-Za-z0-9]{0,11}>")]
    private static partial Regex Tags();

    // "I>i have..." : what's left of "<I>" when the model drops the "<".
    [GeneratedRegex(@"^[A-Za-z]{1,4}>(?=\S)")]
    private static partial Regex BrokenTagStart();

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Thinking();

    /// <summary>Strips reasoning blocks, wrapper tags and quotes some models add around the answer.</summary>
    public static string Clean(string raw)
    {
        var s = Thinking().Replace(raw ?? "", "").Trim();
        if (s.StartsWith("<text>")) s = s[6..];
        if (s.EndsWith("</text>")) s = s[..^7];
        s = s.Trim('\n', '\r');
        if (s.StartsWith("```") && s.EndsWith("```") && s.Length >= 6) s = s[3..^3].Trim('\n', '\r');
        // Small models sometimes wrap words in markup (<i>, <b>, <fixed>) or leave half a tag at the start.
        s = Tags().Replace(s, "");
        s = BrokenTagStart().Replace(s, "");
        if (s.Trim().Length == 0) throw new InvalidOperationException("The AI returned an empty answer.");
        return s;
    }
}

/// <summary>
/// Works with any server that speaks the OpenAI chat-completions format: Ollama, LM Studio, OpenAI,
/// Gemini's OpenAI endpoint, OpenRouter, Groq, and most self-hosted servers.
/// </summary>
public sealed class OpenAiCompatibleRewriter : IAiRewriter
{
    private readonly HttpClient _http;
    private readonly Uri _endpoint;
    private readonly string _model;
    private readonly Uri? _ollamaNative; // Ollama's own API: lets us keep the model loaded and cap output

    /// <summary>True for a local Ollama server (port 11434).</summary>
    public bool IsOllama => _ollamaNative is not null;

    public OpenAiCompatibleRewriter(string baseUrl, string model, string? apiKey, HttpMessageHandler? handler = null)
    {
        // "localhost" tries IPv6 first; local servers that only listen on 127.0.0.1 then cost ~2 s per request.
        var url = System.Text.RegularExpressions.Regex.Replace(baseUrl.Trim(), @"^(https?://)localhost(?=[:/]|$)", "${1}127.0.0.1",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        _endpoint = new Uri(url.TrimEnd('/') + "/chat/completions");
        _model = model;
        if (_endpoint.IsLoopback && _endpoint.Port == 11434)
            _ollamaNative = new Uri($"{_endpoint.Scheme}://{_endpoint.Authority}/api/chat");
        _http = handler is null
            ? new HttpClient(new HttpClientHandler { UseProxy = !_endpoint.IsLoopback })
            : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(_endpoint.IsLoopback ? 120 : 45); // local models can be slow to load
        if (!string.IsNullOrWhiteSpace(apiKey))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
    }

    public async Task<string> RewriteAsync(string text, RewriteStyle style, CancellationToken ct = default) =>
        AiPrompts.Clean(await AskAsync(AiPrompts.System, AiPrompts.User(text, style), null, ct).ConfigureAwait(false));

    public async Task<string> ContinueAsync(string text, CancellationToken ct = default) =>
        AiPrompts.CleanContinuation(text, await AskAsync(AiPrompts.ContinueSystem, AiPrompts.ContinueUser(AiPrompts.TailForPrediction(text)), 24, ct, predict: true).ConfigureAwait(false));

    private async Task<string> AskAsync(string system, string user, int? maxTokens, CancellationToken ct, bool predict = false)
    {
        if (_ollamaNative is not null) return await AskOllamaAsync(system, user, maxTokens, predict, ct).ConfigureAwait(false);
        var payload = new Dictionary<string, object>
        {
            ["model"] = _model,
            ["stream"] = false,
            ["messages"] = new object[]
            {
                new { role = "system", content = system },
                new { role = "user", content = user },
            },
        };
        if (maxTokens is { } m) payload["max_tokens"] = m;
        if (predict) { payload["temperature"] = 0.2; payload["stop"] = new[] { "\n" }; }
        var body = JsonSerializer.Serialize(payload);
        using var resp = await _http.PostAsync(_endpoint, new StringContent(body, Encoding.UTF8, "application/json"), ct)
            .ConfigureAwait(false);
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"AI server answered {(int)resp.StatusCode}: {(json.Length > 200 ? json[..200] : json)}");

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    private async Task<string> AskOllamaAsync(string system, string user, int? maxTokens, bool predict, CancellationToken ct)
    {
        var options = new Dictionary<string, object> { ["temperature"] = predict ? 0.2 : 0.1 };
        if (maxTokens is { } m) options["num_predict"] = m;
        if (predict) options["stop"] = new[] { "\n" };
        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["model"] = _model,
            ["stream"] = false,
            ["keep_alive"] = "30m",
            ["options"] = options,
            ["messages"] = new object[]
            {
                new { role = "system", content = system },
                new { role = "user", content = user },
            },
        });
        using var resp = await _http.PostAsync(_ollamaNative, new StringContent(body, Encoding.UTF8, "application/json"), ct)
            .ConfigureAwait(false);
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Ollama answered {(int)resp.StatusCode}: {(json.Length > 200 ? json[..200] : json)}");
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("message").GetProperty("content").GetString() ?? "";
    }
}

/// <summary>Turns an AI-corrected version of the text into issues the card, badge and Tab strip understand.</summary>
public static class AiGrammar
{
    public static IReadOnlyList<Issue> IssuesFromCorrection(string original, string corrected)
    {
        // Keep the original's leading/trailing whitespace; models often drop it.
        int lead = original.Length - original.TrimStart().Length;
        int trail = original.Length - original.TrimEnd().Length;
        corrected = original[..lead] + corrected.Trim() + original[(original.Length - trail)..];
        if (corrected == original) return Array.Empty<Issue>();

        var issues = new List<Issue>();
        int pos = 0;
        int? start = null;
        var removed = new StringBuilder();
        var added = new StringBuilder();

        void Flush()
        {
            if (start is null) return;
            issues.Add(new Issue
            {
                Offset = start.Value,
                Length = removed.Length,
                Original = removed.ToString(),
                Message = "AI suggestion",
                RuleId = "AI",
                IssueType = "ai",
                Suggestions = new[] { added.ToString() },
                Chosen = 0,
            });
            start = null;
            removed.Clear();
            added.Clear();
        }

        foreach (var seg in WordDiff.Compute(original, corrected))
        {
            switch (seg.Kind)
            {
                case SegmentKind.Same:
                    Flush();
                    pos += seg.Text.Length;
                    break;
                case SegmentKind.Removed:
                    start ??= pos;
                    removed.Append(seg.Text);
                    pos += seg.Text.Length;
                    break;
                case SegmentKind.Added:
                    start ??= pos;
                    added.Append(seg.Text);
                    break;
            }
        }
        Flush();
        return issues;
    }

    /// <summary>LanguageTool issues first; AI issues are added where they don't overlap one.</summary>
    /// <summary>
    /// Merges LanguageTool's and the AI's fixes. The AI fixes whole sentences, so where both touch the same
    /// words, or words right next to each other, the AI's fix wins; otherwise "he dont know what he are doing"
    /// could get LanguageTool's "he's" and the AI's "is" at once.
    /// </summary>
    public static IReadOnlyList<Issue> Merge(string text, IReadOnlyList<Issue> languageTool, IReadOnlyList<Issue> ai)
    {
        bool Touches(Issue l, Issue a)
        {
            int lEnd = l.Offset + Math.Max(l.Length, 1), aEnd = a.Offset + Math.Max(a.Length, 1);
            if (a.Offset < lEnd && l.Offset < aEnd) return true;
            int gapStart = Math.Min(lEnd, aEnd), gapEnd = Math.Max(l.Offset, a.Offset);
            if (gapEnd < gapStart || gapEnd > text.Length) return false;
            return text[gapStart..gapEnd].All(char.IsWhiteSpace);
        }
        var merged = new List<Issue>(ai);
        merged.AddRange(languageTool.Where(l => !ai.Any(a => Touches(l, a))));
        return merged.OrderBy(i => i.Offset).ToList();
    }
}
