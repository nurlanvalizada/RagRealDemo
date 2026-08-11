# RagRealDemo — working notes for agents

Read [`CONTEXT.md`](./CONTEXT.md) before naming anything. It is the glossary the code is
built from, and it is opinionated: Search returns evidence and never an answer, a Chunk has
no existence apart from its Document, an Answer without Citations is a guess. Match those
words in code, in tests, and in conversation.

[`docs/adr/`](./docs/adr) holds the decisions that are hard to reverse. Read them before
changing the schema, the vector store, the retrieval strategy, or how the agent is created.
[`docs/TROUBLESHOOTING.md`](./docs/TROUBLESHOOTING.md) holds the environment and upstream
landmines — check it before debugging anything that smells like infrastructure.

## Commands

```bash
docker compose up -d                                  # Postgres + pgvector on :5433
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/RagRealDemo.Api
DOCKER_API_VERSION=1.41 dotnet test                   # the env var is required on this machine
dotnet ef migrations add <Name> --project src/RagRealDemo.Core --startup-project src/RagRealDemo.Api --output-dir Persistence/Migrations
```

`dotnet-ef` is a **local** tool (`.config/dotnet-tools.json`) pinned to 10.x — the global
install on this machine is 9.x and cannot read this model. Run `dotnet tool restore` first
on a fresh clone.

## Layout

`src/RagRealDemo.Core` holds the domain, ingestion, retrieval and agent, and has **no
ASP.NET dependency**. Keep it that way — it is what makes ingestion and retrieval testable
without a web host. `src/RagRealDemo.Api` is the host, the endpoints and the Blazor UI.

The Blazor pages call this host's own HTTP API through `RagApiClient` rather than the
services in-process. That is deliberate: the UI exercises the contract an external client
gets. Do not "optimise" it into a direct service call.

## Things that will bite

- **Warnings are errors** (`Directory.Build.props`). A vulnerable transitive package fails
  the build rather than shipping. That is how `Microsoft.AspNetCore.OpenApi` was caught and
  removed; do not silence it globally.
- **Embedding dimension is fixed at 1536 in the schema.** `OpenAI:EmbeddingModel` looks
  swappable and is not. See ADR-0001.
- **There is no ANN index and that is on purpose.** See ADR-0003 before adding one.
- **Never let a chunk span a page boundary.** Page-level citations depend on it.
- **`OpenAI:ApiKey` never goes in `appsettings.json`.** User-secrets in development,
  `OpenAI__ApiKey` in the environment elsewhere.
- **A `BackgroundService` that throws stops the host.** `IngestionWorker` resolves its
  dependencies inside its try block for that reason. Do not move that resolution out.
- **`AsyncLocal` does not survive `yield return`.** An async iterator restores the execution
  context on every yield. `RagAgent.AskAsync` runs the agent in a worker task feeding a
  channel so `SearchTrace` survives the run; inlining it back into the iterator makes
  citations silently empty.
- **Never start a switch arm with a relational pattern in a `.razor` file.** Razor reads the
  leading `<` as a tag and loses the rest of the file, reporting every `@code` member as an
  undeclared local.
- **Chunk offsets must index into the traced page text.** The chunk map is drawn from them;
  if they drift, it draws confidently wrong boundaries. A test asserts the round trip.

## Testing

Integration tests run against a real pgvector container — the vector column type, the cosine
operator and the cascade delete are database behaviour and cannot be verified in memory.
They use `DeterministicEmbeddingGenerator`, so they need no API key and cost nothing. Its
distances are **not** comparable to real embeddings, which is why those tests relax
`MaxDistance`; do not copy that value into production config.

Tests share one database, so scope a search to its own document rather than relying on
ranking across a corpus other tests also wrote to.
