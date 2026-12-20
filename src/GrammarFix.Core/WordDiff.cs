using System.Text.RegularExpressions;

namespace GrammarFix.Core;

/// <summary>Word-level diff, used to show what an AI rewrite changed.</summary>
public static partial class WordDiff
{
    [GeneratedRegex(@"\s+|[\p{L}\p{M}\p{N}'’]+|.", RegexOptions.Singleline)]
    private static partial Regex Token();

    public static IReadOnlyList<Segment> Compute(string before, string after)
    {
        var a = Token().Matches(before).Select(m => m.Value).ToArray();
        var b = Token().Matches(after).Select(m => m.Value).ToArray();

        // Very long inputs: skip the O(n*m) table and show a plain replace.
        if ((long)a.Length * b.Length > 4_000_000)
            return new[] { new Segment(before, SegmentKind.Removed), new Segment(after, SegmentKind.Added) };

        var lcs = new int[a.Length + 1, b.Length + 1];
        for (int i = a.Length - 1; i >= 0; i--)
            for (int j = b.Length - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var result = new List<Segment>();
        int x = 0, y = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && a[x] == b[y]) { Add(a[x], SegmentKind.Same); x++; y++; }
            else if (y < b.Length && (x == a.Length || lcs[x, y + 1] >= lcs[x + 1, y])) { Add(b[y], SegmentKind.Added); y++; }
            else { Add(a[x], SegmentKind.Removed); x++; }
        }
        return result;

        void Add(string text, SegmentKind kind)
        {
            if (result.Count > 0 && result[^1].Kind == kind)
                result[^1] = new Segment(result[^1].Text + text, kind);
            else
                result.Add(new Segment(text, kind));
        }
    }
}
