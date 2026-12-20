using System.Text;

namespace GrammarFix.Core;

public static class Corrector
{
    /// <summary>
    /// Applies the chosen suggestion of every accepted issue to <paramref name="text"/>.
    /// Issues that overlap an earlier accepted issue are skipped, so the result is always well formed.
    /// Also returns display segments (unchanged / removed / added) for showing the diff.
    /// </summary>
    public static Correction Apply(string text, IEnumerable<Issue> issues)
    {
        var sb = new StringBuilder(text.Length + 16);
        var segments = new List<Segment>();
        int pos = 0, applied = 0;

        foreach (var issue in issues.Where(i => i.Accepted).OrderBy(i => i.Offset).ThenBy(i => i.Length))
        {
            if (issue.Offset < pos || issue.Offset < 0 || issue.Offset + issue.Length > text.Length)
                continue; // overlaps a fix we already applied, or out of range

            if (issue.Offset > pos)
                AddSame(text.Substring(pos, issue.Offset - pos));

            var original = text.Substring(issue.Offset, issue.Length);
            var replacement = issue.Replacement!;
            if (original.Length > 0) segments.Add(new Segment(original, SegmentKind.Removed));
            if (replacement.Length > 0) segments.Add(new Segment(replacement, SegmentKind.Added));
            sb.Append(replacement);
            pos = issue.Offset + issue.Length;
            applied++;
        }

        if (pos < text.Length) AddSame(text.Substring(pos));
        return new Correction(sb.ToString(), segments, applied);

        void AddSame(string s)
        {
            sb.Append(s);
            segments.Add(new Segment(s, SegmentKind.Same));
        }
    }
}
