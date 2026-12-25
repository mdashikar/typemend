using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrammarFix.Core;

public enum RewriteStyle { Fix, Polite, Shorter, Formal, Casual }

/// <summary>Any AI model that can rewrite a piece of text.</summary>
public interface IAiRewriter
{
    Task<string> RewriteAsync(string text, RewriteStyle style, CancellationToken ct = default);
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
        new(AiProviderKind.Ollama, "Ollama (local, free)", "http://localhost:11434/v1", "llama3.2:3b", false, true),
        new(AiProviderKind.LmStudio, "LM Studio (local, free)", "http://localhost:1234/v1", "", false, true),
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
        if (s.Length == 0) throw new InvalidOperationException("The AI returned an empty answer.");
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

    public OpenAiCompatibleRewriter(string baseUrl, string model, string? apiKey, HttpMessageHandler? handler = null)
    {
        _endpoint = new Uri(baseUrl.TrimEnd('/') + "/chat/completions");
        _model = model;
        _http = handler is null
            ? new HttpClient(new HttpClientHandler { UseProxy = !_endpoint.IsLoopback })
            : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(_endpoint.IsLoopback ? 120 : 45); // local models can be slow to load
        if (!string.IsNullOrWhiteSpace(apiKey))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
    }

    public async Task<string> RewriteAsync(string text, RewriteStyle style, CancellationToken ct = default)
    {
        var body = JsonSerializer.Serialize(new
        {
            model = _model,
            stream = false,
            messages = new object[]
            {
                new { role = "system", content = AiPrompts.System },
                new { role = "user", content = AiPrompts.User(text, style) },
            },
        });
        using var resp = await _http.PostAsync(_endpoint, new StringContent(body, Encoding.UTF8, "application/json"), ct)
            .ConfigureAwait(false);
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"AI server answered {(int)resp.StatusCode}: {(json.Length > 200 ? json[..200] : json)}");

        using var doc = JsonDocument.Parse(json);
        var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
        return AiPrompts.Clean(content ?? "");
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
    public static IReadOnlyList<Issue> Merge(IReadOnlyList<Issue> languageTool, IReadOnlyList<Issue> ai)
    {
        var merged = new List<Issue>(languageTool);
        foreach (var a in ai)
        {
            bool overlaps = languageTool.Any(l =>
                a.Offset < l.Offset + Math.Max(l.Length, 1) && l.Offset < a.Offset + Math.Max(a.Length, 1));
            if (!overlaps) merged.Add(a);
        }
        return merged.OrderBy(i => i.Offset).ToList();
    }
}
