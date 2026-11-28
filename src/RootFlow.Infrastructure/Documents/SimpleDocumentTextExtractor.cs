using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Root.Ia.Documents;
using Root.Ia.Models;
using Root.Ia.OpenAI;
using RootFlow.Application.Abstractions.Documents;
using RootFlow.Infrastructure.Configuration;
using OpenAiOptions = RootFlow.Infrastructure.Configuration.OpenAiOptions;
using RootIaOpenAiOptions = Root.Ia.OpenAI.OpenAiOptions;
using RootIaExtractor = Root.Ia.Documents.DocumentTextExtractor;
using IDocumentTextExtractor = RootFlow.Application.Abstractions.Documents.IDocumentTextExtractor;

namespace RootFlow.Infrastructure.Documents;

/// <summary>
/// RF-30: thin adapter over <c>Root.Ia.Documents</c>. The parsing (PDF, DOCX, PPTX, XLSX, text) and the image
/// reading moved to the shared package; this class keeps RootFlow's contract (path based <see cref="StoredFile"/>,
/// <see cref="DocumentExtraction"/> with the usage RF-06 charges). Same provider and model as before: images go to
/// OpenAI with <see cref="OpenAiOptions.ChatModel"/>.
/// </summary>
public sealed class SimpleDocumentTextExtractor : IDocumentTextExtractor
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly OpenAiOptions _openAiOptions;

    public SimpleDocumentTextExtractor(
        IHttpClientFactory httpClientFactory,
        IOptions<OpenAiOptions> openAiOptions)
    {
        _httpClientFactory = httpClientFactory;
        _openAiOptions = openAiOptions.Value;
    }

    public bool RequiresAi(StoredFile file)
        => RootIaExtractor.RequiresModel(file.FileName, file.ContentType);

    public async Task<string> ExtractTextAsync(StoredFile file, CancellationToken cancellationToken = default)
        => (await ExtractAsync(file, cancellationToken)).Text;

    public async Task<DocumentExtraction> ExtractAsync(StoredFile file, CancellationToken cancellationToken = default)
    {
        var extractor = new RootIaExtractor(RequiresAi(file) ? ImageModel() : null);

        ExtractedDocument extracted;
        try
        {
            await using var content = File.OpenRead(file.StoragePath);
            extracted = await extractor.ExtractAsync(content, file.FileName, file.ContentType, ct: cancellationToken);
        }
        catch (DocumentExtractionException exception)
        {
            // Callers already turn InvalidOperationException into a clear message.
            throw new InvalidOperationException(exception.Message, exception);
        }

        var call = extracted.ModelCalls.FirstOrDefault();
        var usage = call is null
            ? null
            : new DocumentExtractionUsage(
                call.Provider,
                call.Model,
                (int)call.Usage.InputTokens,
                (int)call.Usage.OutputTokens,
                (int)(call.Usage.InputTokens + call.Usage.OutputTokens));

        return new DocumentExtraction(extracted.Text, usage);
    }

    private OpenAiLanguageModel ImageModel()
    {
        if (string.IsNullOrWhiteSpace(_openAiOptions.ApiKey))
        {
            throw new InvalidOperationException("OpenAI API key is not configured. Image text extraction is unavailable.");
        }

        return new OpenAiLanguageModel(
            _httpClientFactory.CreateClient(),
            new RootIaOptions { Mode = AiProvider.OpenAI, ApiKey = _openAiOptions.ApiKey, Model = _openAiOptions.ChatModel },
            NullLogger<OpenAiLanguageModel>.Instance,
            // The image call never sent a temperature; keep it that way.
            new RootIaOpenAiOptions { BaseUrl = _openAiOptions.BaseUrl, Temperature = null });
    }
}
