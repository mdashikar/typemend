namespace Typemend.Core;

/// <summary>Check-flow helpers shared by the Windows and the macOS/Linux apps.</summary>
public static class Assist
{
    /// <summary>
    /// Runs the AI grammar check and merges its fixes with LanguageTool's.
    /// On failure returns <paramref name="lt"/> itself and an error in <c>Error</c>.
    /// </summary>
    public static async Task<(CheckResult Result, int AiIssues, long Ms, string? Error)> AddAiIssuesAsync(
        IAiRewriter ai, string text, CheckResult lt, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var corrected = await ai.RewriteAsync(text, RewriteStyle.Fix, ct).ConfigureAwait(false);
            var aiIssues = AiGrammar.IssuesFromCorrection(text, corrected);
            var merged = AiGrammar.Merge(text, lt.Issues, aiIssues);
            return (lt with { Issues = merged }, aiIssues.Count, sw.ElapsedMilliseconds, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e) { return (lt, 0, sw.ElapsedMilliseconds, e.Message); }
    }

    /// <summary>Whether it's worth asking the AI to predict how <paramref name="text"/> continues.</summary>
    public static bool ShouldPredict(string text)
    {
        var trimmed = text.TrimEnd();
        if (trimmed.Length < 3) return false;
        if (text.EndsWith('\n')) return false;
        return !".!?".Contains(trimmed[^1]);
    }
}
