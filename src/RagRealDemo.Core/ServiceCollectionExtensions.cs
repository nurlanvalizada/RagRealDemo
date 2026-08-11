using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Responses;
using RagRealDemo.Core.Agents;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Ingestion;
using RagRealDemo.Core.Persistence;
using RagRealDemo.Core.Retrieval;
using RagRealDemo.Core.Tracing;

namespace RagRealDemo.Core;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRag(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<OpenAIOptions>(configuration.GetSection(OpenAIOptions.SectionName));
        services.Configure<ChunkingOptions>(configuration.GetSection(ChunkingOptions.SectionName));
        services.Configure<EmbeddingOptions>(configuration.GetSection(EmbeddingOptions.SectionName));
        services.Configure<RetrievalOptions>(configuration.GetSection(RetrievalOptions.SectionName));

        services.AddDbContext<RagDbContext>(options =>
            options.UseNpgsql(
                configuration.GetConnectionString("Postgres")
                    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured."),
                npgsql => npgsql.UseVector()));

        services.AddSingleton<OpenAIClient>(sp =>
        {
            var openAI = sp.GetRequiredService<IOptions<OpenAIOptions>>().Value;
            if (string.IsNullOrWhiteSpace(openAI.ApiKey))
            {
                throw new InvalidOperationException(
                    "OpenAI:ApiKey is not configured. Set it with 'dotnet user-secrets set \"OpenAI:ApiKey\" \"sk-...\"' " +
                    "or the OpenAI__ApiKey environment variable.");
            }

            return new OpenAIClient(openAI.ApiKey);
        });

        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp =>
        {
            var openAI = sp.GetRequiredService<IOptions<OpenAIOptions>>().Value;
            return sp.GetRequiredService<OpenAIClient>()
                .GetEmbeddingClient(openAI.EmbeddingModel)
                .AsIEmbeddingGenerator(EmbeddingOptions.Dimensions);
        });

        services.AddSingleton<IUploadStaging>(_ => new FileSystemUploadStaging());
        services.AddSingleton<IngestionQueue>();
        services.AddSingleton<LiveTraceBus>();
        services.AddSingleton<SearchTrace>();
        services.AddSingleton<AgentSessionCache>(_ => new AgentSessionCache());
        services.AddSingleton<DocumentSearchTool>();

        services.AddSingleton<ITextExtractor, PdfTextExtractor>();
        services.AddSingleton<ITextExtractor, PlainTextExtractor>();
        services.AddSingleton<PageAwareChunker>();

        services.AddScoped<DocumentIntake>();
        services.AddScoped<DocumentIngestor>();
        services.AddScoped<ChunkSearch>();

        services.AddSingleton<AIAgent>(sp =>
        {
            var openAI = sp.GetRequiredService<IOptions<OpenAIOptions>>().Value;
            var tool = sp.GetRequiredService<DocumentSearchTool>();

            // Responses API rather than Chat Completions. Not a preference: the Chat
            // Completions streaming translation in Microsoft.Extensions.AI.OpenAI 10.8.3
            // probes "$.choices[0].delta.reasoning_content" on every streamed chunk, and
            // OpenAI's final usage chunk carries an empty choices array, so the lookup
            // throws IndexOutOfRange and kills every streamed answer. The Responses API
            // is a separate translation path — and the one OpenAI recommends for gpt-5.
            //
            // AsAIAgent wires the function-calling loop: the agent decides when to call
            // search_documents, and the framework executes it and feeds the result back.
            // OPENAI001: the Responses client is still marked experimental in the OpenAI SDK.
            // Taken knowingly — the non-experimental path is the one that crashes.
#pragma warning disable OPENAI001
            return sp.GetRequiredService<OpenAIClient>()
                .GetResponsesClient()
#pragma warning restore OPENAI001
                .AsAIAgent(
                    model: openAI.ChatModel,
                    instructions: AgentInstructions.Text,
                    name: "corpus-analyst",
                    description: "Answers questions about the ingested document corpus, with citations.",
                    tools: [tool.Create()],
                    loggerFactory: sp.GetRequiredService<ILoggerFactory>(),
                    services: sp);
        });

        services.AddSingleton<RagAgent>();
        services.AddHostedService<IngestionWorker>();

        return services;
    }
}
