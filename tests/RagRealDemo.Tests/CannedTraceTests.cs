using RagRealDemo.Core.Tracing;
using Shouldly;

namespace RagRealDemo.Tests;

/// <summary>
/// The canned traces are the fallback for a demonstration where the database, the API key or
/// the network has already failed. They are hand-authored JSON, so nothing but a test stops
/// them drifting out of step with the stage types — and they would drift silently, only
/// failing in front of an audience.
/// </summary>
public class CannedTraceTests
{
    private static IReadOnlyList<TraceStage> Load(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RagRealDemo.sln")))
        {
            directory = directory.Parent;
        }

        directory.ShouldNotBeNull("the repository root should be findable from the test output directory");

        var path = Path.Combine(directory.FullName, "src", "RagRealDemo.Api", "wwwroot", "samples", name);
        return TraceJson.Deserialize(File.ReadAllText(path));
    }

    [Fact]
    public void The_recorded_ingestion_walks_the_whole_pipeline()
    {
        var stages = Load("canned-ingestion-trace.json");

        stages.Select(s => s.Title).ShouldBe(["Fingerprint", "Extraction", "Chunking", "Embedding", "Storage"]);
        stages.ShouldAllBe(s => s.Explanation.Length > 0);
    }

    [Fact]
    public void The_recorded_chunks_line_up_with_the_recorded_page()
    {
        var stages = Load("canned-ingestion-trace.json");
        var page = stages.OfType<ExtractionStage>().Single().Pages.Single();
        var chunks = stages.OfType<ChunkingStage>().Single().Chunks;

        // Offsets that do not match the page would draw a chunk map that is simply wrong,
        // and the recorded example is precisely the one nobody re-checks before presenting.
        chunks.ShouldNotBeEmpty();
        foreach (var chunk in chunks)
        {
            page.Text.Substring(chunk.Start, chunk.Length).ShouldBe(chunk.Text);
        }

        chunks[0].OverlapLength.ShouldBe(0);
        chunks.Skip(1).ShouldAllBe(c => c.OverlapLength > 0);
    }

    [Fact]
    public void The_recorded_question_shows_the_agent_searching_twice()
    {
        var stages = Load("canned-ask-trace.json");
        var calls = stages.OfType<ToolCallStage>().ToList();

        // The whole reason this example exists is to show the loop. One search would make it
        // indistinguishable from a plain retrieval pipeline.
        calls.Count.ShouldBe(2);
        calls[0].SearchedFor.ShouldNotBe(calls[0].OriginalQuestion);
        calls.Select(c => c.SearchedFor).Distinct().Count().ShouldBe(2);

        // And it must show a rejection, or the threshold has nothing to explain.
        calls.SelectMany(c => c.Candidates).ShouldContain(c => !c.Accepted);

        stages.OfType<AnswerStage>().Single().SearchCount.ShouldBe(2);
    }
}
