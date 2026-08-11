using System.Net.Http.Headers;
using System.Net.ServerSentEvents;
using System.Text;
using System.Text.Json;
using RagRealDemo.Core.Agents;
using RagRealDemo.Core.Tracing;

namespace RagRealDemo.Api;

/// <summary>
/// The Blazor pages' view of this host's own HTTP API. Going over HTTP rather than
/// calling the services directly means the UI is a real test of the contract an
/// external client would get, not a shortcut around it.
/// </summary>
public sealed class RagApiClient(IHttpClientFactory factory)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IngestAccepted?> UploadAsync(
        Stream content,
        string fileName,
        string contentType,
        string? sourceId,
        CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        form.Add(file, "file", fileName);

        if (!string.IsNullOrWhiteSpace(sourceId))
        {
            form.Add(new StringContent(sourceId), "sourceId");
        }

        var response = await Client().PostAsync("/api/documents", form, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<IngestAccepted>(Json, cancellationToken);
    }

    public async Task<IReadOnlyList<DocumentSummary>> ListDocumentsAsync(CancellationToken cancellationToken) =>
        await Client().GetFromJsonAsync<List<DocumentSummary>>("/api/documents", Json, cancellationToken) ?? [];

    public async Task DeleteDocumentAsync(Guid id, CancellationToken cancellationToken)
    {
        var response = await Client().DeleteAsync($"/api/documents/{id}", cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyList<SearchResponse>> SearchAsync(string query, CancellationToken cancellationToken)
    {
        var response = await Client().PostAsJsonAsync("/api/search", new SearchRequest(query, null), Json, cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<List<SearchResponse>>(Json, cancellationToken) ?? [];
    }

    /// <summary>Streams an answer, yielding prose as it arrives and citations once it is done.</summary>
    public async IAsyncEnumerable<AnswerUpdate> AskAsync(
        string question,
        string? conversationId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ask")
        {
            Content = JsonContent.Create(new AskRequest(question, conversationId), options: Json)
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await Client().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var parser = SseParser.Create(stream, (_, bytes) =>
            JsonSerializer.Deserialize<AskEvent>(Encoding.UTF8.GetString(bytes), Json));

        await foreach (var item in parser.EnumerateAsync(cancellationToken))
        {
            if (item.Data is null)
            {
                continue;
            }

            if (item.EventType == "error" && item.Data.Error is { } error)
            {
                yield return new AnswerUpdate.Failed(error);
            }
            else if (item.EventType == "stage" && item.Data.Stage is { } stage)
            {
                yield return new AnswerUpdate.Stage(stage);
            }
            else if (item.EventType == "citations" && item.Data.Citations is { } citations)
            {
                yield return new AnswerUpdate.Citations(citations);
            }
            else if (item.Data.Delta is { Length: > 0 } delta)
            {
                yield return new AnswerUpdate.Text(delta);
            }
        }
    }

    public async Task<IReadOnlyList<TraceSummary>> ListTracesAsync(CancellationToken cancellationToken) =>
        await Client().GetFromJsonAsync<List<TraceSummary>>("/api/learn/traces", Json, cancellationToken) ?? [];

    public Task<TraceDetail?> GetIngestionTraceAsync(Guid documentId, CancellationToken cancellationToken) =>
        GetTraceAsync($"/api/learn/traces/ingestion/{documentId}", cancellationToken);

    public Task<TraceDetail?> GetAskTraceAsync(Guid id, CancellationToken cancellationToken) =>
        GetTraceAsync($"/api/learn/traces/ask/{id}", cancellationToken);

    public async Task<Projection?> GetProjectionAsync(Guid? documentId, string? query, CancellationToken cancellationToken)
    {
        var url = "/api/learn/projection";
        var parameters = new List<string>();

        if (documentId is { } id)
        {
            parameters.Add($"documentId={id}");
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            parameters.Add($"query={Uri.EscapeDataString(query)}");
        }

        if (parameters.Count > 0)
        {
            url += "?" + string.Join('&', parameters);
        }

        return await Client().GetFromJsonAsync<Projection>(url, Json, cancellationToken);
    }

    /// <summary>Follows an ingestion as it happens. Ends when the run does.</summary>
    public async IAsyncEnumerable<TraceStage> WatchIngestionAsync(
        Guid documentId,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/documents/{documentId}/trace/stream");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await Client().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var parser = SseParser.Create(stream, (_, bytes) =>
            JsonSerializer.Deserialize<TraceStage>(Encoding.UTF8.GetString(bytes), Json));

        await foreach (var item in parser.EnumerateAsync(cancellationToken))
        {
            if (item.Data is { } stage)
            {
                yield return stage;
            }
        }
    }

    /// <summary>
    /// Loads a trace shipped with the application. Reaches no database, no model provider and
    /// no network beyond this host, so the walkthrough still works when the demonstration
    /// environment does not — which is the moment it is most needed.
    /// </summary>
    public async Task<IReadOnlyList<TraceStage>> GetCannedTraceAsync(string name, CancellationToken cancellationToken) =>
        await Client().GetFromJsonAsync<List<TraceStage>>($"/samples/{name}", Json, cancellationToken) ?? [];

    /// <summary>Ingests a document shipped with the application, through the ordinary pipeline.</summary>
    public async Task<IngestAccepted?> UploadSampleAsync(string name, CancellationToken cancellationToken)
    {
        var bytes = await Client().GetByteArrayAsync($"/samples/{name}", cancellationToken);
        using var content = new MemoryStream(bytes);

        return await UploadAsync(content, name, "text/markdown", Path.GetFileNameWithoutExtension(name), cancellationToken);
    }

    private async Task<TraceDetail?> GetTraceAsync(string url, CancellationToken cancellationToken)
    {
        var response = await Client().GetAsync(url, cancellationToken);

        return response.StatusCode == System.Net.HttpStatusCode.NotFound
            ? null
            : await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<TraceDetail>(Json, cancellationToken);
    }

    private HttpClient Client() => factory.CreateClient("api");
}
