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

    public async Task<string> RewriteAsync(string text, RewriteStyle style, CancellationToken ct = default) =>
        AiPrompts.Clean(await AskAsync(AiPrompts.System, AiPrompts.User(text, style), 4096, ct).ConfigureAwait(false));

    public async Task<string> ContinueAsync(string text, CancellationToken ct = default) =>
        AiPrompts.CleanContinuation(text, await AskAsync(AiPrompts.ContinueSystem, AiPrompts.ContinueUser(text), 64, ct).ConfigureAwait(false));

    private async Task<string> AskAsync(string system, string user, int maxTokens, CancellationToken ct)
    {
        var response = await _client.Messages.Create(new MessageCreateParams
        {
            Model = _model,
            MaxTokens = Math.Max(maxTokens, 1024),
            System = system,
            OutputConfig = new OutputConfig { Effort = Effort.Low },
            Messages = [new UserMessageParam { Content = user }],
        }, ct).ConfigureAwait(false);

        if (response.StopReason == StopReason.Refusal)
            throw new InvalidOperationException("Claude declined this request.");
        return string.Concat(response.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));
    }
}
