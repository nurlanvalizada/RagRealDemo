# RagRealDemo

Agentic RAG over your own documents, in .NET 10. Upload PDFs; ask questions; get answers
that cite the page they came from — or an honest "I couldn't find that."

The agent is not handed search results. It holds a `search_documents` tool and decides
whether to search, how to word the search, and whether one search was enough.

## Stack

| Piece | Choice |
| --- | --- |
| Agent | Microsoft Agent Framework (`Microsoft.Agents.AI`), on the OpenAI **Responses** API |
| Models | OpenAI — `gpt-5-nano` chat, `text-embedding-3-small` embeddings (both configurable) |
| Vectors | Postgres 18 + pgvector 0.8.2, exact cosine scan |
| Data access | EF Core 10 + `Pgvector.EntityFrameworkCore` |
| PDF text | PdfPig |
| API | ASP.NET Core Minimal API, SSE streaming |
| UI | Blazor Server, talking to the API over HTTP |

## Running it

```bash
docker compose up -d                                        # Postgres + pgvector on :5433
cd src/RagRealDemo.Api
dotnet user-secrets set "OpenAI:ApiKey" "sk-..."            # never appsettings.json
dotnet run
```

Open the printed URL. Upload a PDF, wait for **Ready**, ask a question.

Migrations are applied automatically on startup in Development only.

## Teaching mode — `/learn`

`/learn` is a walkthrough of this pipeline for people who have never built one. It is not an
animation of an idea: every run of the real pipeline records a Trace, and `/learn` replays it
a step at a time.

**`/learn/ingest`** — fingerprint and the dedupe decision, the recovered text, then **the page
with its chunk boundaries drawn over it**, overlap regions in their own colour. Then the
embedding: batch counts, and the opening values of a real vector.

**`/learn/ask`** — the question, then the agent's own search wording next to it, then every
candidate with its distance, **including the ones the threshold rejected**. If the agent
searches again, that appears as another step. Then the answer and its citations.

Relevance is shown twice on purpose. The distance bars are the honest picture — real numbers,
nothing transformed. The scatter plot is 1536 dimensions crushed into two, which throws most
of the difference away, so it renders with that stated on it and is never the explanation for
why something was retrieved.

Both walkthroughs offer **"play a recorded example"**, which needs no database, no API key and
no network — for the demonstration where something else has already failed.

## API

| | |
| --- | --- |
| `POST /api/documents` | multipart `file`, optional `sourceId`. `202` + document id; ingestion runs in the background |
| `GET /api/documents` | every document and its ingestion status |
| `GET /api/documents/{id}` | one document's status |
| `DELETE /api/documents/{id}` | removes the document and its chunks |
| `POST /api/search` | `{ query, documentId? }` → passages. Evidence only, no model call beyond the embedding |
| `POST /api/ask` | `{ question, conversationId? }` → SSE: `stage` and `token` events, then `citations` |
| `GET /api/learn/traces` | every recorded run, newest first |
| `GET /api/learn/traces/ingestion/{documentId}` | the recording of one ingestion |
| `GET /api/learn/traces/ask/{id}` | the recording of one question |
| `GET /api/learn/projection?query=` | chunk embeddings flattened to two dimensions (lossy) |
| `GET /api/documents/{id}/trace/stream` | SSE, an ingestion's stages as they happen |

`POST /api/search` exists so retrieval can be judged without the LLM in the way. When an
answer is wrong, that endpoint tells you whether retrieval or the agent is at fault.

```bash
curl -F file=@handbook.pdf -F sourceId=handbook http://localhost:5000/api/documents
curl -N -H 'Content-Type: application/json' \
     -d '{"question":"What is the refund window?"}' \
     http://localhost:5000/api/ask
```

## How ingestion works

`POST` → hash and stage the bytes → `202` → background worker → PdfPig extracts a text
layer → **reject if there is almost none** (a scanned PDF, which would otherwise ingest
"successfully" with nothing in it) → chunk within page boundaries → embed in batches →
`Ready`.

Uploading the same bytes twice returns the existing document. Uploading a new file under
an existing `sourceId` replaces that document's chunks rather than adding to them.

## Configuration

`appsettings.json` — `Chunking:MaxCharacters` (1000), `Chunking:OverlapCharacters` (150),
`Retrieval:TopK` (8), `Retrieval:MaxDistance` (0.6), `OpenAI:ChatModel`, `OpenAI:EmbeddingModel`.

`Retrieval:MaxDistance` is the one to tune first. It is the floor below which a passage is
treated as irrelevant, and it is what stops the agent from answering confidently off
passages that had nothing to do with the question.

**`OpenAI:ApiKey` is never read from `appsettings.json`** — user-secrets in development,
`OpenAI__ApiKey` in the environment elsewhere.

## Tests

```bash
dotnet test    # needs Docker: Testcontainers starts a real pgvector
```

On Docker Engine older than 24 (API < 1.44), Testcontainers cannot negotiate a version and
reports the daemon as unavailable. Pin it:

```bash
DOCKER_API_VERSION=1.41 dotnet test
```

Integration tests use a deterministic stand-in embedding generator, so they need no API key
and cost nothing.

## Design

Read [`CONTEXT.md`](./CONTEXT.md) first — it is the glossary the code is named after.
[`docs/adr/`](./docs/adr) records the decisions that are hard to reverse, including why
there is deliberately no HNSW index yet, and why the agent runs on the Responses API rather
than Chat Completions.

When something breaks, [`docs/TROUBLESHOOTING.md`](./docs/TROUBLESHOOTING.md) lists the
failures already diagnosed here — an upstream streaming defect, a Docker API mismatch, the
Postgres 18 volume change, and an EF key-generation trap whose symptom points nowhere near
its cause.

[`CLAUDE.md`](./CLAUDE.md) is the orientation file for coding agents.

## Not included

Auth, multi-tenancy, OCR for scanned PDFs, hybrid keyword search, reranking, persisted
conversations, an evaluation harness.
