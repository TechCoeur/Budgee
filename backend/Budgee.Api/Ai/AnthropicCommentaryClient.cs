using Anthropic;
using Anthropic.Models.Beta.Messages;
using Budgee.Application.Planning;
using Budgee.Domain.Shared;

namespace Budgee.Api.Ai;

// BG-57: Claude through the official Anthropic C# SDK. Configured with Ai__AnthropicApiKey (a Render secret);
// without it the app reports AI commentary as unavailable. Ai__Model overrides the default model.
public sealed class AnthropicCommentaryClient(IConfiguration config, ILogger<AnthropicCommentaryClient> log) : IAiCommentaryClient
{
    public const string DefaultModel = "claude-opus-5-5";
    private readonly string? key = config["Ai:AnthropicApiKey"];
    private AnthropicClient? client;

    public bool Configured => !string.IsNullOrWhiteSpace(key);
    public string Model => string.IsNullOrWhiteSpace(config["Ai:Model"]) ? DefaultModel : config["Ai:Model"]!;

    public async Task<AiTextResult> Complete(string system, string user, CancellationToken ct)
    {
        Rules.Require(Configured, "AI_UNAVAILABLE", "AI commentary is not available right now.", 503);
        client ??= new AnthropicClient { ApiKey = key!, Timeout = TimeSpan.FromSeconds(60), MaxRetries = 2 };
        try
        {
            var response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = Model,
                MaxTokens = 4000,
                System = system,
                Messages = [new BetaUserMessageParam { Content = user }],
                OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
                // Server-side refusal fallback: a declined request is re-served by the recommended fallback model.
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
            }, ct);
            var text = string.Join("\n", response.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(t => t.Text));
            var refused = response.StopReason == "refusal";
            if (refused) log.LogWarning("AI commentary declined by {Model}", response.Model);
            return new(refused ? null : text, response.Model, refused);
        }
        catch (Exception ex) when (ex is not RuleViolation && ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "AI commentary request failed");
            throw new RuleViolation("AI_FAILED", "AI commentary could not be generated right now. Try again later.", 503);
        }
    }
}
