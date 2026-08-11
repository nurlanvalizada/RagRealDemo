namespace RagRealDemo.Core.Documents;

/// <summary>
/// Where a Document is in its journey from accepted to answerable.
/// Only <see cref="Ready"/> documents are visible to Search.
/// </summary>
public enum IngestionStatus
{
    Pending = 0,
    Processing = 1,
    Ready = 2,
    Failed = 3
}
