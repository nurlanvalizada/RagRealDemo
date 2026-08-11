# EF Core owns the schema; no vector-store abstraction

`Microsoft.Extensions.VectorData` offers a pgvector connector that would make the vector store swappable for Qdrant, Azure AI Search or Redis by changing a package reference. We rejected it and use EF Core with `Pgvector.EntityFrameworkCore` instead, so that one `DbContext` and one migration history own every table.

## Considered Options

The two cannot coexist cleanly: the VectorData connector creates and shapes its own collection, while EF migrations expect to own the DDL for every table. Adopting both would give the Chunk table two sources of truth.

We chose EF Core because this project's needs are relational as much as vectorial — Document as an aggregate root, cascade delete of Chunks, Ingestion Status transitions, uniqueness on Content Hash — and none of that is what a vector-store abstraction is for. The portability VectorData buys is portability we have already declined in ADR-0001 by pinning to pgvector.

## Consequences

Moving to a different vector store later means rewriting the retrieval layer, not swapping a package. That is the accepted cost.
