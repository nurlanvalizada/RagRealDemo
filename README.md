# RagRealDemo

**Agentic RAG over your own PDFs, in .NET 10 — and a walkthrough that shows you exactly how it
works.**

Upload a document. Ask a question. Get an answer that cites the page it came from, or an
honest *"I couldn't find that."*

Then open `/learn` and watch the whole thing happen, one step at a time, on your own files.

[![build](https://github.com/nurlanvelizade/RagRealDemo/actions/workflows/ci.yml/badge.svg)](https://github.com/nurlanvelizade/RagRealDemo/actions/workflows/ci.yml)
[![license: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](./LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)

---

## The part most RAG demos skip

Retrieval is easy to build and hard to *see*. Chunk boundaries, the wording the model actually
searched with, the passages it nearly used — all of it normally happens invisibly and is then
thrown away.

Here every run is recorded and replayable.

### Where the cuts land

Chunk boundaries drawn over the page they came from. Yellow is overlap — text belonging to two
passages at once, so a sentence spanning a cut stays findable from either side.

![The chunking stage, showing chunk boundaries and overlap drawn over the page text](docs/images/learn-chunking.png)

### What the agent actually searched for

The question you asked, beside the words the agent chose instead. Every candidate passage with
its real distance, and the threshold as a line they run into.

![The search stage, showing the reworded query and candidate passages with distances](docs/images/learn-search.png)

### A passage becoming a vector

![The embedding stage, showing a passage and the first 48 values of its vector](docs/images/learn-embedding.png)

### An answer that admits what it doesn't know

Two searches, three cited passages — and a straight refusal on the half of the question the
documents don't cover.

![The answer stage, showing an answer that says the documents do not specify who pays for return shipping](docs/images/learn-answer.png)

---

## Quick start

```bash
git clone https://github.com/nurlanvelizade/RagRealDemo.git
cd RagRealDemo

docker compose up -d                                   # Postgres 18 + pgvector on :5433

cd src/RagRealDemo.Api
dotnet user-secrets set "OpenAI:ApiKey" "sk-..."       # never appsettings.json
dotnet run
```

Open the printed URL. Upload a PDF, wait for **Ready**, ask a question. Then visit `/learn`.

No documents to hand? `/learn/ingest` has a **"use the sample document"** button, and a
**"play a recorded example"** that needs no database, no API key and no network at all.

Requirements: [.NET 10 SDK](https://dotnet.microsoft.com/download), Docker, and an
[OpenAI API key](https://platform.openai.com/api-keys). A full walkthrough costs well under a
cent — `gpt-5-nano` is about $0.05 per million input tokens and embeddings about $0.02.

---

## What it does

The agent is **not** handed search results. It holds a `search_documents` tool and decides
whether to search, how to word the search, and whether one search was enough.

```
                    ┌──────────────────────────────┐
   your question ──▶│  agent                       │
                    │    "should I search at all?" │
                    └──────────┬───────────────────┘
                               │ search_documents("refund period days")
                               ▼
                    ┌──────────────────────────────┐
                    │  embed → pgvector → top 8    │
                    │  drop anything past 0.80     │
                    └──────────┬───────────────────┘
                               │ passages, with page numbers
                               ▼
                    ┌──────────────────────────────┐
                    │  enough?  ──no──▶ search again│
                    │     │yes                      │
                    └─────┴────────┬─────────────────┘
                                   ▼
                          answer + citations
```

Nobody wrote that retry loop. In a real run recorded here, the agent searched **six times**,
rewording the query each time, before it was satisfied.

## Stack

| Piece | Choice |
| --- | --- |
| Agent | Microsoft Agent Framework (`Microsoft.Agents.AI` 1.17) on the OpenAI **Responses** API |
| Models | `gpt-5-nano` chat, `text-embedding-3-small` embeddings — both configurable |
| Vectors | Postgres 18 + pgvector 0.8.2, exact cosine scan |
| Data access | EF Core 10 + `Pgvector.EntityFrameworkCore` |
| PDF text | PdfPig (Apache-2.0, no OCR) |
| API | ASP.NET Core Minimal API, server-sent events |
| UI | Blazor Server, talking to its own API over HTTP |
| Tests | xUnit + Testcontainers against real pgvector |

## How ingestion works

`POST` → hash and stage the bytes → `202 Accepted` → background worker → PdfPig extracts a
text layer → **reject if there is almost none** (a scanned PDF, which would otherwise ingest
"successfully" with nothing in it) → chunk within page boundaries → embed in batches → `Ready`.

Uploading the same bytes twice returns the existing document. Uploading a new file under an
existing `sourceId` **replaces** that document's chunks rather than adding a second copy that
would surface alongside the first in every later search.

![The corpus page, listing documents and their ingestion status](docs/images/app-home.png)

## API

| | |
| --- | --- |
| `POST /api/documents` | multipart `file`, optional `sourceId`. `202` + id; ingestion runs in the background |
| `GET /api/documents` | every document and its ingestion status |
| `GET /api/documents/{id}` | one document's status |
| `DELETE /api/documents/{id}` | removes the document and its chunks |
| `POST /api/search` | `{ query, documentId? }` → passages. **No LLM involved** |
| `POST /api/ask` | `{ question, conversationId? }` → SSE: `stage` and `token` events, then `citations` |
| `GET /api/learn/traces` | every recorded run, newest first |
| `GET /api/learn/traces/ingestion/{documentId}` | the recording of one ingestion |
| `GET /api/learn/traces/ask/{id}` | the recording of one question |
| `GET /api/learn/projection?query=` | chunk embeddings flattened to two dimensions (lossy) |
| `GET /api/documents/{id}/trace/stream` | SSE, an ingestion's stages as they happen |

`POST /api/search` exists so retrieval can be judged **without the LLM in the way**. When an
answer is wrong, that endpoint tells you whether retrieval or the agent is at fault.

```bash
curl -F file=@handbook.pdf -F sourceId=handbook http://localhost:5000/api/documents

curl -N -H 'Content-Type: application/json' \
     -d '{"question":"What is the refund window?"}' \
     http://localhost:5000/api/ask
```

## Configuration

`appsettings.json`:

| Key | Default | Notes |
| --- | --- | --- |
| `Retrieval:MaxDistance` | `0.80` | The first knob to tune. See below |
| `Retrieval:TopK` | `8` | Passages considered per search |
| `Chunking:MaxCharacters` | `1000` | Target passage size |
| `Chunking:OverlapCharacters` | `150` | Repeated between neighbours |
| `Chunking:MinimumExtractedCharacters` | `100` | Below this, a file is treated as a scan |
| `OpenAI:ChatModel` | `gpt-5-nano` | |
| `OpenAI:EmbeddingModel` | `text-embedding-3-small` | **Not** freely swappable — see ADR-0001 |

**`OpenAI:ApiKey` is never read from `appsettings.json`** — user-secrets in development,
`OpenAI__ApiKey` in the environment elsewhere.

### About that threshold

`Retrieval:MaxDistance` is what lets the agent say *"not in these documents"* instead of
answering from whatever was least bad. Measured against `text-embedding-3-small` on this
corpus:

| | cosine distance |
| --- | --- |
| passages that genuinely answer the question | **0.55 – 0.79** |
| questions the corpus knows nothing about | **0.89 – 0.99** |

`0.80` sits in the gap. Your corpus may differ — use `POST /api/search` to measure yours
rather than guessing, which is exactly how this number was found.

## Tests

```bash
dotnet test
```

Integration tests run against a real pgvector container and use a deterministic stand-in
embedding generator, so they need **no API key and cost nothing**.

On Docker Engine older than 24 (API < 1.44), Testcontainers cannot negotiate a version and
reports the daemon as unavailable. Pin it:

```bash
DOCKER_API_VERSION=1.41 dotnet test
```

## Design notes

Read [`CONTEXT.md`](./CONTEXT.md) first — it is the glossary the code is named after, and it
is opinionated: *Search returns evidence, never an answer*; *a Chunk has no existence apart
from its Document*; *an Answer without Citations is a guess*.

[`docs/adr/`](./docs/adr) records the decisions that are hard to reverse:

- [0001](docs/adr/0001-embedding-dimension-is-a-one-way-door.md) — the embedding dimension is fixed in the schema, and the config key that looks swappable is not
- [0002](docs/adr/0002-ef-core-owns-the-schema-not-a-vector-store-abstraction.md) — EF Core owns the schema; no vector-store abstraction
- [0003](docs/adr/0003-exact-vector-scan-until-volume-justifies-an-index.md) — **the missing ANN index is deliberate**; read before "fixing" it
- [0004](docs/adr/0004-agent-runs-on-the-openai-responses-api.md) — why the agent runs on an API the SDK still marks experimental
- [0005](docs/adr/0005-ingestion-is-asynchronous-and-the-queue-is-in-memory.md) — why ingestion is asynchronous over a queue a restart may lose
- [0006](docs/adr/0006-traces-are-json-payloads-recorded-unconditionally.md) — why traces are payloads, and always on

[`docs/TROUBLESHOOTING.md`](./docs/TROUBLESHOOTING.md) lists the failures already diagnosed
here — each one had an error message that pointed away from its cause. [`CLAUDE.md`](./CLAUDE.md)
is the orientation file for coding agents.

## Privacy

Traces store the **full recovered text** of every ingested document, so the database contains
your documents in readable form. That is what makes the walkthrough possible. Keep it local,
and never publish a dump of it.

## Not included

Auth, multi-tenancy, OCR for scanned PDFs, hybrid keyword search, reranking, persisted
conversations, an evaluation harness. Each was cut deliberately, not overlooked.

## License

[MIT](./LICENSE).
