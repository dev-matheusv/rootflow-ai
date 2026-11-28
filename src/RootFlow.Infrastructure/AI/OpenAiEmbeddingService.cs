using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Root.Ia.Embeddings;
using Root.Ia.Models;
using Root.Ia.OpenAI;
using RootFlow.Application.Abstractions.AI;
using RootFlow.Infrastructure.Configuration;
using OpenAiOptions = RootFlow.Infrastructure.Configuration.OpenAiOptions;
using RootIaOpenAiOptions = Root.Ia.OpenAI.OpenAiOptions;

namespace RootFlow.Infrastructure.AI;

/// <summary>
/// RF-30: <see cref="IEmbeddingService"/> over <c>Root.Ia.OpenAI</c>. Same model
/// (<see cref="OpenAiOptions.EmbeddingModel"/>, text-embedding-3-small), same batches of 100, no dimensions override,
/// so stored vectors stay compatible and nothing needs reindexing.
/// </summary>
public sealed class OpenAiEmbeddingService : IEmbeddingService
{
    private const int EmbeddingBatchSize = 100;

    private readonly HttpClient _httpClient;
    private readonly OpenAiOptions _options;
    private readonly ILogger<OpenAiEmbeddingGenerator> _logger;

    public OpenAiEmbeddingService(
        HttpClient httpClient,
        IOptions<OpenAiOptions> options,
        ILogger<OpenAiEmbeddingGenerator> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<float[]> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken = default)
    {
        var results = await GenerateEmbeddingsAsync([text], cancellationToken);
        return results[0];
    }

    public async Task<IReadOnlyList<float[]>> GenerateEmbeddingsAsync(
        IReadOnlyList<string> inputs,
        CancellationToken cancellationToken = default)
    {
        if (inputs.Count == 0)
        {
            return Array.Empty<float[]>();
        }

        EnsureConfigured();

        var generator = new OpenAiEmbeddingGenerator(
            _httpClient,
            new RootIaOptions { Mode = AiProvider.OpenAI, ApiKey = _options.ApiKey },
            new RootIaOpenAiOptions
            {
                BaseUrl = _options.BaseUrl,
                EmbeddingModel = _options.EmbeddingModel,
                EmbeddingBatchSize = EmbeddingBatchSize,
            },
            _logger);

        var result = await generator.GenerateAsync(inputs, EmbeddingPurpose.Document, cancellationToken);
        return result.Vectors;
    }

    private void EnsureConfigured()
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new InvalidOperationException("OpenAI API key is not configured.");
        }

        if (string.IsNullOrWhiteSpace(_options.EmbeddingModel))
        {
            throw new InvalidOperationException("OpenAI embedding model is not configured.");
        }
    }
}
