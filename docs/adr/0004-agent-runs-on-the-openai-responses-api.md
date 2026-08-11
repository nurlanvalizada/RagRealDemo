# The agent runs on the OpenAI Responses API, not Chat Completions

The Agent is created from `OpenAIClient.GetResponsesClient()`, an API the OpenAI .NET SDK
still marks experimental (`OPENAI001`, suppressed at the call site in
`ServiceCollectionExtensions`). This is not a preference for the newer API. The stable path
is broken for our use.

## Considered Options

Chat Completions was the original choice. Every streamed answer failed with
`ArgumentOutOfRangeException`. The cause is in `Microsoft.Extensions.AI.OpenAI` 10.8.3:

```csharp
private static bool TryGetReasoningDelta(StreamingChatCompletionUpdate update, out string? reasoningText)
    => update.Patch.TryGetValue("$.choices[0].delta.reasoning_content"u8, out reasoningText) && ...
```

It is called on every streamed chunk with no guard, and `JsonPatch` throws rather than
returning `false` when the path cannot be resolved. OpenAI's final usage chunk carries an
empty `choices` array, so the last chunk of every stream throws. Not specific to a model or
to tool use.

The alternatives were: drop streaming and use `RunAsync` (loses the feature the UI was built
around), pin an older package (none of the available versions predates the defect), or move
to a different translation path. The Responses API is a separate code path in the same
library, and is the API OpenAI recommends for the gpt-5 family regardless.

## Consequences

We depend on an SDK surface that may change before it stabilises. If a release of
`Microsoft.Extensions.AI.OpenAI` fixes the Chat Completions path, revisiting this is a
two-line change — `GetChatClient(model).AsAIAgent(...)` — and the `OPENAI001` suppression
goes with it.
