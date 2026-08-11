# Traces are JSON payloads, recorded on every run

Every Ingestion and every Query records a Trace: an ordered list of Stages stored as a single
`jsonb` payload, in `ingestion_traces` and `ask_traces`. Tracing is not opt-in and has no
sampling.

## Considered Options

Modelling Stages as tables was rejected. What is worth showing a learner changes constantly —
a field here, a new Stage there — and a schema migration for each iteration would stop that
changing. The payload is read only to be replayed, never queried by its contents, so the usual
argument for modelling it does not apply.

Tracing on request was rejected for a sharper reason: the run you want to explain is almost
always one that has already happened. A flag would have to be set before the interesting run,
which is exactly when nobody knows it will be interesting.

## Consequences

The Extraction Stage stores the recovered text of every page, so a document costs roughly a
second copy of its own text. That is the price of the chunk map, which draws boundaries over
the page they were cut from and cannot be reconstructed without it.

Failed runs are traced too. A scanned PDF is the most instructive failure this pipeline has,
and its Trace stops after Extraction and says why.

Chunk offsets in a Trace must index into the page text in the same Trace. `PageAwareChunker`
emits offsets for that reason, and a test asserts the round trip on every ingestion — if the
two drift apart, every boundary drawn on screen becomes fiction while still looking correct.
