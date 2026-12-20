namespace GrammarFix.Core;

/// <summary>One problem LanguageTool found in the checked text.</summary>
public sealed class Issue
{
    /// <summary>Start of the problem, in UTF-16 code units (same unit as C# string indexes and LanguageTool offsets).</summary>
    public int Offset { get; init; }
    public int Length { get; init; }
    /// <summary>The text that is wrong, as it appears in the original.</summary>
    public string Original { get; init; } = "";
    public string Message { get; init; } = "";
    public string RuleId { get; init; } = "";
    /// <summary>LanguageTool issue type: misspelling, grammar, typographical, style, ...</summary>
    public string IssueType { get; init; } = "";
    public IReadOnlyList<string> Suggestions { get; init; } = Array.Empty<string>();

    /// <summary>Index into <see cref="Suggestions"/> to apply, or -1 to leave this issue alone.</summary>
    public int Chosen { get; set; }

    public bool Accepted => Chosen >= 0 && Chosen < Suggestions.Count;
    public string? Replacement => Accepted ? Suggestions[Chosen] : null;
}

public enum SegmentKind { Same, Removed, Added }

public readonly record struct Segment(string Text, SegmentKind Kind);

public sealed record Correction(string Text, IReadOnlyList<Segment> Segments, int AppliedCount);
