# RagRealDemo

A retrieval-augmented question-answering service. Callers upload source files; the service makes their contents answerable in natural language, with every answer traceable back to the text it came from.

## Language

### Corpus

**Document**:
A single uploaded source file and everything derived from it. The unit a caller uploads, lists, and deletes.
_Avoid_: File, upload, record

**Chunk**:
A contiguous span of one Document's text, small enough to be retrieved and reasoned over on its own. Has no existence apart from its Document.
_Avoid_: Segment, passage, fragment, node

**Source Id**:
A caller-owned identifier for the real-world thing a Document represents. Two uploads sharing a Source Id are two revisions of the same thing, not two Documents.
_Avoid_: External id, key, reference

**Content Hash**:
A fingerprint of an uploaded file's bytes. Two uploads sharing a Content Hash are the same file, uploaded twice.
_Avoid_: Checksum, digest, fingerprint

**Embedding**:
A Chunk's meaning expressed as a fixed-length vector, so that closeness in vector space stands in for closeness in meaning.
_Avoid_: Vector, encoding, representation

### Ingestion

**Ingestion**:
The act of turning an uploaded file into a Document with retrievable Chunks. Accepted immediately, completed later.
_Avoid_: Indexing, processing, import

**Extraction**:
Recovering a Document's text from its uploaded format. A file with no recoverable text cannot become a Document.
_Avoid_: Parsing, reading, conversion

**Ingestion Status**:
Where a Document is in its journey from accepted to answerable. A Document is only searchable once it is Ready.
_Avoid_: State, stage, progress

### Answering

**Query**:
The caller's question, in their own words.
_Avoid_: Prompt, question, input

**Search**:
Finding the Chunks whose Embeddings sit closest to a Query's. Search returns evidence, never an answer.
_Avoid_: Lookup, retrieval, matching

**Agent**:
The reasoner that receives a Query, decides when and how often to Search, and composes the Answer. It chooses its own evidence rather than being handed it.
_Avoid_: Assistant, bot, model, chain

**Answer**:
The Agent's natural-language response to a Query, grounded in Citations.
_Avoid_: Completion, response, result

**Citation**:
The link from a claim in an Answer back to the specific Chunk that supports it. An Answer without Citations is a guess.
_Avoid_: Reference, source, footnote

### Explaining

**Trace**:
A recording of one complete run — an Ingestion or a Query — kept so a person can walk through it afterwards. A Trace is written to be understood, not to be searched.
_Avoid_: Log, audit, history, telemetry

**Stage**:
One step of a Trace, carrying what happened, how long it took, and an explanation of why the pipeline works that way.
_Avoid_: Step, event, phase, span

**Candidate**:
A Chunk that a Search considered, whether or not it was close enough to be used. The rejected Candidates are what make the relevance threshold explicable.
_Avoid_: Result, match, hit
