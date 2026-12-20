using Anthropic;
using Anthropic.Models.Messages;

namespace GrammarFix.Core;

public enum RewriteStyle { Fix, Polite, Shorter, Formal, Casual }

/// <summary>
/// Optional AI rewrite. Only called when the user clicks a Rewrite button,
/// and only the selected text is sent.
/// </summary>
public sealed class ClaudeRewriter
{
    public const string DefaultModel = "claude-haiku-5-5";

    private readonly AnthropicClient _client;
    private readonly string _model;

    public ClaudeRewriter(string apiKey, string? model = null)
    {
        _client = new AnthropicClient { ApiKey = apiKey };
        _model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model;
    }

    private const string SystemPrompt =
        "You are a writing assistant built into a desktop grammar checker. The user selected a piece of text " +
        "they are about to send (often a chat message or an email). Rewrite it as instructed. Keep the writer's " +
        "meaning, language, voice, emoji, names, links and line breaks. Do not add greetings, sign-offs, quotes, " +
        "explanations or notes. Reply with the rewritten text only.";

    public static string Instruction(RewriteStyle style) => style switch
    {
        RewriteStyle.Fix => "Fix grammar, spelling and punctuation only. Change as little as possible.",
        RewriteStyle.Polite => "Make it sound more polite and friendly, keeping it about the same length.",
        RewriteStyle.Shorter => "Make it shorter and clearer without losing anything important.",
        RewriteStyle.Formal => "Make it more formal and professional.",
        RewriteStyle.Casual => "Make it sound more casual and natural, like a friendly chat message.",
        _ => "Fix grammar, spelling and punctuation only.",
    };

    public async Task<string> RewriteAsync(string text, RewriteStyle style, CancellationToken ct = default)
    {
        var response = await _client.Messages.Create(new MessageCreateParams
        {
            Model = _model,
            MaxTokens = 4096,
            System = SystemPrompt,
            OutputConfig = new OutputConfig { Effort = Effort.Low },
            Messages =
            [
                new UserMessageParam
                {
                    Content = $"{Instruction(style)}\n\n<text>\n{text}\n</text>",
                },
            ],
        }, ct).ConfigureAwait(false);

        if (response.StopReason == StopReason.Refusal)
            throw new InvalidOperationException("Claude declined to rewrite this text.");

        var result = string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text)).Trim();
        if (result.StartsWith("<text>")) result = result[6..];
        if (result.EndsWith("</text>")) result = result[..^7];
        result = result.Trim('\n', '\r');
        if (result.Length == 0) throw new InvalidOperationException("Claude returned an empty rewrite.");
        return result;
    }
}
