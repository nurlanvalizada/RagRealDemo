# Embedding dimension is fixed at 1536 across the corpus

pgvector stores Embeddings in a `vector(N)` column whose width is fixed at DDL time, and similarity between vectors from different models is meaningless — so the embedding model is not swappable the way the chat model is. We pin the column at **1536** dimensions (`text-embedding-3-small`) and record the embedding model name on every Chunk row.

## Consequences

Changing the embedding model later requires a schema migration *and* a full re-embed of every Chunk in the corpus. The per-row model name exists so that migration can identify stale rows and run incrementally rather than as a stop-the-world rebuild.

Configuration exposes `OpenAI:EmbeddingModel` for symmetry with the chat model, but changing it without a migration produces silently wrong Search results rather than an error. Any replacement model must also be 1536-dimensional.
