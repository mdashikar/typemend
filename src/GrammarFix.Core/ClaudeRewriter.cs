using Anthropic;
using Anthropic.Models.Messages;

namespace GrammarFix.Core;


/// <summary>
/// Optional AI rewrite. Only called when the user clicks a Rewrite button,
/// and only the selected text is sent.
/// </summary>
public sealed class ClaudeRewriter : IAiRewriter
{
    public const string DefaultModel = "claude-haiku-5-5";

    private readonly AnthropicClient _client;
    private readonly string _model;

    public ClaudeRewriter(string apiKey, string? model = null)
    {
        _client = new AnthropicClient { ApiKey = apiKey };
        _model = string.IsNullOrWhiteSpace(model) ? DefaultModel : model;
    }

    public async Task<string> RewriteAsync(string text, RewriteStyle style, CancellationToken ct = default)
    {
        var response = await _client.Messages.Create(new MessageCreateParams
        {
            Model = _model,
            MaxTokens = 4096,
            System = AiPrompts.System,
            OutputConfig = new OutputConfig { Effort = Effort.Low },
            Messages =
            [
                new UserMessageParam
                {
                    Content = AiPrompts.User(text, style),
                },
            ],
        }, ct).ConfigureAwait(false);

        if (response.StopReason == StopReason.Refusal)
            throw new InvalidOperationException("Claude declined to rewrite this text.");

        return AiPrompts.Clean(string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text)));
    }
}
