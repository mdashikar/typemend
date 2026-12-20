using System.Net.Http;
using System.Text.Json;

namespace GrammarFix.Core;

public sealed record CheckResult(IReadOnlyList<Issue> Issues, string LanguageCode, string LanguageName, double Confidence = 1.0);

public sealed class LanguageToolException : Exception
{
    public LanguageToolException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Talks to a LanguageTool HTTP server (normally the local one on 127.0.0.1).</summary>
public sealed class LanguageToolClient : IDisposable
{
    private readonly HttpClient _http;
    public Uri BaseUri { get; }

    public LanguageToolClient(string baseUrl, TimeSpan? timeout = null)
    {
        BaseUri = new Uri(baseUrl.TrimEnd('/') + "/");
        // No proxy: the local server must never be reached through a system proxy.
        _http = new HttpClient(new HttpClientHandler { UseProxy = !BaseUri.IsLoopback })
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(20),
        };
    }

    /// <summary>True if the server answers at all (used to decide whether to start the local one).</summary>
    public async Task<bool> IsAliveAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using var resp = await _http.GetAsync(new Uri(BaseUri, "v2/languages"), cts.Token).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
    }

    /// <param name="language">"auto" or a code such as "en-US".</param>
    /// <param name="motherTongue">Optional code of the writer's native language; helps catch false friends.</param>
    /// <param name="picky">Ask for stricter style checks.</param>
    public async Task<CheckResult> CheckAsync(string text, string language = "auto", string? motherTongue = null,
        bool picky = false, string preferredEnglish = "en-US", CancellationToken ct = default)
    {
        var form = new List<KeyValuePair<string, string>>
        {
            new("text", text),
            new("language", string.IsNullOrWhiteSpace(language) ? "auto" : language),
        };
        if (form[1].Value == "auto") form.Add(new("preferredVariants", preferredEnglish));
        if (!string.IsNullOrWhiteSpace(motherTongue)) form.Add(new("motherTongue", motherTongue));
        if (picky) form.Add(new("level", "picky"));

        string body;
        try
        {
            using var resp = await _http.PostAsync(new Uri(BaseUri, "v2/check"), new FormUrlEncodedContent(form), ct)
                .ConfigureAwait(false);
            body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            // LanguageTool rejects the whole request when motherTongue isn't one of its languages
            // (e.g. Bengali). Retry without it rather than failing every check.
            if ((int)resp.StatusCode == 400 && !string.IsNullOrWhiteSpace(motherTongue))
                return await CheckAsync(text, language, null, picky, preferredEnglish, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                throw new LanguageToolException($"LanguageTool answered {(int)resp.StatusCode}: {Trim(body)}");
        }
        catch (HttpRequestException e)
        {
            throw new LanguageToolException($"Can't reach LanguageTool at {BaseUri}. Is it running?", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new LanguageToolException("LanguageTool took too long to answer.", e);
        }

        var result = Parse(text, body);

        // Auto-detect is unreliable on short, informal chat messages (it picked Swedish for casual English).
        // Unless the text is long and the detector is sure, fall back to the preferred English variant.
        var english = preferredEnglish.Split('-')[0];
        if (form[1].Value == "auto" && !result.LanguageCode.StartsWith(english, StringComparison.OrdinalIgnoreCase)
            && (text.Length < 120 || result.Confidence < 0.9))
            return await CheckAsync(text, preferredEnglish, motherTongue, picky, preferredEnglish, ct).ConfigureAwait(false);
        return result;
    }

    /// <summary>Parses a /v2/check JSON response. Public so it can be tested without a server.</summary>
    public static CheckResult Parse(string text, string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var issues = new List<Issue>();

        if (root.TryGetProperty("matches", out var matches))
        {
            foreach (var m in matches.EnumerateArray())
            {
                int offset = m.GetProperty("offset").GetInt32();
                int length = m.GetProperty("length").GetInt32();
                if (offset < 0 || length < 0 || offset + length > text.Length) continue;

                var suggestions = new List<string>();
                if (m.TryGetProperty("replacements", out var reps))
                    foreach (var r in reps.EnumerateArray().Take(5))
                        if (r.TryGetProperty("value", out var v) && v.GetString() is { } s)
                            suggestions.Add(s);

                string ruleId = "", issueType = "";
                if (m.TryGetProperty("rule", out var rule))
                {
                    ruleId = rule.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "";
                    issueType = rule.TryGetProperty("issueType", out var it) ? it.GetString() ?? "" : "";
                }

                issues.Add(new Issue
                {
                    Offset = offset,
                    Length = length,
                    Original = text.Substring(offset, length),
                    Message = m.TryGetProperty("message", out var msg) ? msg.GetString() ?? "" : "",
                    RuleId = ruleId,
                    IssueType = issueType,
                    Suggestions = suggestions,
                    Chosen = suggestions.Count > 0 ? 0 : -1,
                });
            }
        }

        string code = "", name = "";
        double confidence = 1.0;
        if (root.TryGetProperty("language", out var lang))
        {
            code = lang.TryGetProperty("code", out var c) ? c.GetString() ?? "" : "";
            name = lang.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
            if (lang.TryGetProperty("detectedLanguage", out var dl) && dl.TryGetProperty("confidence", out var conf)
                && conf.ValueKind == JsonValueKind.Number)
                confidence = conf.GetDouble();
        }
        return new CheckResult(issues, code, name, confidence);
    }

    private static string Trim(string s) => s.Length > 200 ? s[..200] + "…" : s;

    public void Dispose() => _http.Dispose();
}
