# Ingestion is asynchronous, and the queue lives in memory

`POST /api/documents` stages the bytes, returns `202 Accepted` with a document id, and hands
the id to an in-process `Channel<Guid>` that a single background worker drains. A Document is
only searchable once its Ingestion Status reaches Ready.

## Considered Options

Ingesting inside the request was rejected: a 200-page PDF is hundreds of embedding calls, so
the request would sit open for minutes, time out behind any proxy, and offer the caller no way
to retry a partial failure. The asynchronous shape costs a status column, a polling client, and
the honesty of never reporting "uploaded" as "answerable".

A durable queue (a table, or a broker) was rejected as scope. The work is idempotent and cheap
to redo, so the failure mode of an in-memory queue — losing what is in flight on restart — is
recoverable by re-queuing.

## Consequences

The worker re-queues every Document left Pending or Processing at startup, which is what makes
the in-memory queue survivable. `Document.MarkProcessing` therefore accepts Processing as a
starting state: a document stranded mid-ingest by a restart must be able to start again.

Ingestion runs sequentially, one document at a time. This is deliberate — embedding calls are
rate limited, and ingestion latency matters far less than upload latency, which the queue has
already decoupled.

Anything thrown while ingesting is recorded on the Document as a failure reason rather than
propagated. A `BackgroundService` that throws stops the host, which would mean a bad upload
taking down the web application. This includes the construction of the ingestor itself, which
is resolved inside the worker's try block for exactly that reason.
