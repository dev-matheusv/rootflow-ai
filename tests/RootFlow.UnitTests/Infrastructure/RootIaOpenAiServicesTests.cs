using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RootFlow.Application.Abstractions.AI;
using RootFlow.Domain.Conversations;
using RootFlow.Infrastructure.AI;
using RootFlow.Infrastructure.Configuration;

namespace RootFlow.UnitTests.Infrastructure;

// RF-30: chat and embeddings now go through Root.Ia.OpenAI. Same model, temperature, batches and response shape.
public sealed class RootIaOpenAiServicesTests
{
    private static readonly IOptions<OpenAiOptions> Options = Microsoft.Extensions.Options.Options.Create(
        new OpenAiOptions { ApiKey = "test-key", ChatModel = "gpt-4.1-mini", EmbeddingModel = "text-embedding-3-small" });

    [Fact]
    public async Task Chat_SendsSystemFirst_SameModelAndTemperature_MapsUsage()
    {
        var handler = new StubHandler("""
            {
              "model": "gpt-4.1-mini-2025-04-14",
              "choices": [ { "message": { "content": "  Resposta [1]  " }, "finish_reason": "stop" } ],
              "usage": { "prompt_tokens": 300, "completion_tokens": 20, "total_tokens": 320 }
            }
            """);
        var service = new OpenAiChatCompletionService(new HttpClient(handler), Options, NullLogger<Root.Ia.OpenAI.OpenAiLanguageModel>.Instance);

        var response = await service.CompleteAsync(new ChatCompletionRequest(
        [
            new ChatPromptMessage(MessageRole.System, "Você é o RootFlow."),
            new ChatPromptMessage(MessageRole.User, "Qual o prazo?"),
        ]));

        Assert.Equal("Resposta [1]", response.Content);
        Assert.Equal("gpt-4.1-mini-2025-04-14", response.ModelName);
        Assert.Equal("openai", response.Provider);
        Assert.Equal(new ChatCompletionUsage(300, 20, 320), response.Usage);

        var body = JsonDocument.Parse(handler.Bodies.Single()).RootElement;
        Assert.Equal("gpt-4.1-mini", body.GetProperty("model").GetString());
        Assert.Equal(0.2, body.GetProperty("temperature").GetDouble());
        Assert.Equal("system", body.GetProperty("messages")[0].GetProperty("role").GetString());
        Assert.Equal("Você é o RootFlow.", body.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal("user", body.GetProperty("messages")[1].GetProperty("role").GetString());
        Assert.False(body.TryGetProperty("max_completion_tokens", out _));
    }

    [Fact]
    public async Task Chat_WithoutKey_FailsAsBefore()
    {
        var service = new OpenAiChatCompletionService(
            new HttpClient(new StubHandler("{}")),
            Microsoft.Extensions.Options.Options.Create(new OpenAiOptions()),
            NullLogger<Root.Ia.OpenAI.OpenAiLanguageModel>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CompleteAsync(new ChatCompletionRequest([new ChatPromptMessage(MessageRole.User, "x")])));
        Assert.Equal("OpenAI API key is not configured.", ex.Message);
    }

    [Fact]
    public async Task Embeddings_SameModel_BatchesOf100_KeepsOrder()
    {
        var handler = new StubHandler(request =>
        {
            var count = JsonDocument.Parse(request).RootElement.GetProperty("input").GetArrayLength();
            var data = string.Join(",", Enumerable.Range(0, count).Reverse()
                .Select(i => $$"""{"object":"embedding","index":{{i}},"embedding":[{{i}}.0,1.0]}"""));
            return $$$"""{"object":"list","model":"text-embedding-3-small","data":[{{{data}}}],"usage":{"prompt_tokens":5,"total_tokens":5}}""";
        });
        var service = new OpenAiEmbeddingService(new HttpClient(handler), Options, NullLogger<Root.Ia.OpenAI.OpenAiEmbeddingGenerator>.Instance);

        var vectors = await service.GenerateEmbeddingsAsync(Enumerable.Range(0, 150).Select(i => $"t{i}").ToList());

        Assert.Equal(150, vectors.Count);
        Assert.Equal(2, handler.Bodies.Count);
        Assert.Equal(0f, vectors[0][0]);
        Assert.Equal(99f, vectors[99][0]);
        Assert.Equal(0f, vectors[100][0]);
        Assert.All(handler.Bodies, b => Assert.Equal("text-embedding-3-small", JsonDocument.Parse(b).RootElement.GetProperty("model").GetString()));
        Assert.All(handler.Bodies, b => Assert.False(JsonDocument.Parse(b).RootElement.TryGetProperty("dimensions", out _)));
    }

    [Fact]
    public async Task Embeddings_Empty_MakesNoCall()
    {
        var handler = new StubHandler("{}");
        var service = new OpenAiEmbeddingService(new HttpClient(handler), Options, NullLogger<Root.Ia.OpenAI.OpenAiEmbeddingGenerator>.Instance);

        Assert.Empty(await service.GenerateEmbeddingsAsync([]));
        Assert.Empty(handler.Bodies);
    }

    private sealed class StubHandler(Func<string, string> respond) : HttpMessageHandler
    {
        public StubHandler(string response)
            : this(_ => response)
        {
        }

        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Bodies.Add(body);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(respond(body), Encoding.UTF8, "application/json"),
            };
        }
    }
}
