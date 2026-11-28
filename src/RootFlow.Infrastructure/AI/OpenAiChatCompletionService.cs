using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Root.Ia.Models;
using Root.Ia.OpenAI;
using RootFlow.Application.Abstractions.AI;
using RootFlow.Domain.Conversations;
using RootFlow.Infrastructure.Configuration;
using OpenAiOptions = RootFlow.Infrastructure.Configuration.OpenAiOptions;
using RootIaOpenAiOptions = Root.Ia.OpenAI.OpenAiOptions;

namespace RootFlow.Infrastructure.AI;

/// <summary>
/// RF-30: <see cref="IChatCompletionService"/> over <c>Root.Ia.OpenAI</c>. Same model (<see cref="OpenAiOptions.ChatModel"/>),
/// same temperature (0.2), same response shape, so ChatService and training mode do not change.
/// </summary>
public sealed class OpenAiChatCompletionService : IChatCompletionService
{
    private const string Purpose = "chat";

    private readonly HttpClient _httpClient;
    private readonly OpenAiOptions _options;
    private readonly ILogger<OpenAiLanguageModel> _logger;

    public OpenAiChatCompletionService(
        HttpClient httpClient,
        IOptions<OpenAiOptions> options,
        ILogger<OpenAiLanguageModel> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ChatCompletionResponse> CompleteAsync(
        ChatCompletionRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureConfigured();

        // RootFlow always sends its instructions as the leading system message(s).
        var system = string.Join(
            "\n\n",
            request.Messages.Where(m => m.Role == MessageRole.System).Select(m => m.Content));
        var messages = request.Messages
            .Where(m => m.Role != MessageRole.System)
            .Select(m => m.Role == MessageRole.Assistant ? ModelMessage.Assistant(m.Content) : ModelMessage.User(m.Content))
            .ToList();

        var model = new OpenAiLanguageModel(
            _httpClient,
            new RootIaOptions { Mode = AiProvider.OpenAI, ApiKey = _options.ApiKey, Model = _options.ChatModel },
            _logger,
            new RootIaOpenAiOptions { BaseUrl = _options.BaseUrl, Temperature = 0.2 });

        var response = await model.CompleteAsync(
            new ModelRequest(Purpose, system.Length == 0 ? null : system, messages),
            cancellationToken);

        if (string.IsNullOrWhiteSpace(response.Text))
        {
            throw new InvalidOperationException("The chat completion response did not include any content.");
        }

        var usage = new ChatCompletionUsage(
            (int)response.Usage.InputTokens,
            (int)response.Usage.OutputTokens,
            (int)(response.Usage.InputTokens + response.Usage.OutputTokens));

        return new ChatCompletionResponse(response.Text.Trim(), response.Model, response.Provider, usage);
    }

    private void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("OpenAI API key is not configured.");
        }

        if (string.IsNullOrWhiteSpace(_options.ChatModel))
        {
            throw new InvalidOperationException("OpenAI chat model is not configured.");
        }
    }
}
