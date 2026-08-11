using System.Net.Http.Headers;
using System.Net.ServerSentEvents;
using System.Text;
using System.Text.Json;
using RagRealDemo.Core.Agents;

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

    private HttpClient Client() => factory.CreateClient("api");
}
