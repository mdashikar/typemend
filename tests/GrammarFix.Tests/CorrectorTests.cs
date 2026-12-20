using GrammarFix.Core;
using Xunit;

public class CorrectorTests
{
    private static Issue I(int offset, int length, string text, params string[] s) => new()
    {
        Offset = offset, Length = length, Original = text.Substring(offset, length),
        Suggestions = s, Chosen = s.Length > 0 ? 0 : -1,
    };

    [Fact]
    public void AppliesFixesInOrder()
    {
        var t = "i has teh apple";
        var r = Corrector.Apply(t, new[] { I(6, 3, t, "the"), I(0, 1, t, "I"), I(2, 3, t, "have") });
        Assert.Equal("I have the apple", r.Text);
        Assert.Equal(3, r.AppliedCount);
    }

    [Fact]
    public void SkipsIgnoredAndOverlapping()
    {
        var t = "abc def ghi";
        var a = I(0, 7, t, "X");
        var b = I(4, 3, t, "Y");      // overlaps a
        var c = I(8, 3, t, "Z");
        c.Chosen = -1;                // user unticked it
        var r = Corrector.Apply(t, new[] { a, b, c });
        Assert.Equal("X ghi", r.Text);
        Assert.Equal(1, r.AppliedCount);
    }

    [Fact]
    public void SegmentsRebuildBothTexts()
    {
        var t = "teh cat";
        var r = Corrector.Apply(t, new[] { I(0, 3, t, "the") });
        Assert.Equal(t, string.Concat(r.Segments.Where(s => s.Kind != SegmentKind.Added).Select(s => s.Text)));
        Assert.Equal(r.Text, string.Concat(r.Segments.Where(s => s.Kind != SegmentKind.Removed).Select(s => s.Text)));
    }

    [Fact]
    public void ChosenAlternativeSuggestionIsUsed()
    {
        var t = "recieve";
        var i = I(0, 7, t, "receive", "relieve");
        i.Chosen = 1;
        Assert.Equal("relieve", Corrector.Apply(t, new[] { i }).Text);
    }

    [Fact]
    public void WordDiffRebuildsBothTexts()
    {
        var a = "hey can u send me the file pls 🙏";
        var b = "Hi, could you please send me the file? 🙏";
        var segs = WordDiff.Compute(a, b);
        Assert.Equal(a, string.Concat(segs.Where(s => s.Kind != SegmentKind.Added).Select(s => s.Text)));
        Assert.Equal(b, string.Concat(segs.Where(s => s.Kind != SegmentKind.Removed).Select(s => s.Text)));
        Assert.Contains(segs, s => s.Kind == SegmentKind.Same && s.Text.Contains("send me the"));
    }

    [Fact]
    public void ParsesLanguageToolJson()
    {
        var text = "teh dog 😀 are here";
        var json = """
        {"language":{"name":"English (US)","code":"en-US"},
         "matches":[
          {"message":"Possible spelling mistake found.","replacements":[{"value":"the"},{"value":"ten"}],
           "offset":0,"length":3,"rule":{"id":"MORFOLOGIK_RULE_EN_US","issueType":"misspelling"}},
          {"message":"Agreement","replacements":[{"value":"is"}],"offset":11,"length":3,
           "rule":{"id":"AGREEMENT","issueType":"grammar"}},
          {"message":"bad offset","replacements":[],"offset":99,"length":3}
         ]}
        """;
        var r = LanguageToolClient.Parse(text, json);
        Assert.Equal("en-US", r.LanguageCode);
        Assert.Equal(2, r.Issues.Count);
        Assert.Equal("teh", r.Issues[0].Original);
        Assert.Equal("are", r.Issues[1].Original); // offsets are UTF-16 units, emoji counts as 2
        Assert.Equal("the dog 😀 is here", Corrector.Apply(text, r.Issues).Text);
    }
}
