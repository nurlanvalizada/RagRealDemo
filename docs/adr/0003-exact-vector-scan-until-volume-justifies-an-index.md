# Exact vector scan until volume justifies an ANN index

Search runs as an exact sequential scan over Chunk Embeddings, with no HNSW or IVFFlat index. This is deliberate: below roughly 50k chunks an exact scan is both faster than it looks and *more accurate* than an approximate index, which trades recall for latency we do not need yet.

## Consequences

A reader who knows pgvector will assume the missing index is an oversight and try to add one. It is not — do not add it until measured query latency is actually a problem.

When that day comes, the index arrives as its own migration, and it must be paired with `hnsw.iterative_scan = 'relaxed_order'`. Search filters Chunks by their Document's Ingestion Status, and HNSW's default `ef_search` of 40 applies the filter *after* the index scan, which silently returns far fewer rows than requested — iterative scans are what make a filtered approximate search return a full result set.
