using Microsoft.EntityFrameworkCore;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Documents;
using RagRealDemo.Core.Tracing;

namespace RagRealDemo.Core.Persistence;

public sealed class RagDbContext(DbContextOptions<RagDbContext> options) : DbContext(options)
{
    public DbSet<Document> Documents => Set<Document>();

    public DbSet<Chunk> Chunks => Set<Chunk>();

    public DbSet<IngestionTraceRecord> IngestionTraces => Set<IngestionTraceRecord>();

    public DbSet<AskTraceRecord> AskTraces => Set<AskTraceRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<Document>(document =>
        {
            document.ToTable("documents");
            document.HasKey(d => d.Id);

            // The domain assigns identity. Left as store-generated, EF infers "already exists"
            // from a non-default key and issues UPDATEs for rows it should be INSERTing.
            document.Property(d => d.Id).ValueGeneratedNever();

            document.Property(d => d.FileName).HasMaxLength(512).IsRequired();
            document.Property(d => d.ContentType).HasMaxLength(255).IsRequired();
            document.Property(d => d.ContentHash).HasMaxLength(64).IsRequired();
            document.Property(d => d.SourceId).HasMaxLength(256);
            document.Property(d => d.FailureReason).HasMaxLength(2048);
            document.Property(d => d.Status).HasConversion<int>();

            // Content Hash identifies the same file uploaded twice; Source Id identifies
            // successive revisions of one thing. Both are unique, for different reasons.
            document.HasIndex(d => d.ContentHash).IsUnique();
            document.HasIndex(d => d.SourceId).IsUnique().HasFilter("source_id IS NOT NULL");
            document.HasIndex(d => d.Status);

            document.HasMany(d => d.Chunks)
                .WithOne()
                .HasForeignKey(c => c.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);

            document.Navigation(d => d.Chunks).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        modelBuilder.Entity<Chunk>(chunk =>
        {
            chunk.ToTable("chunks");
            chunk.HasKey(c => c.Id);
            chunk.Property(c => c.Id).ValueGeneratedNever();

            chunk.Property(c => c.Text).IsRequired();
            chunk.Property(c => c.EmbeddingModel).HasMaxLength(128).IsRequired();
            chunk.Property(c => c.Embedding).HasColumnType($"vector({EmbeddingOptions.Dimensions})").IsRequired();

            chunk.HasIndex(c => new { c.DocumentId, c.Ordinal }).IsUnique();

            // No ANN index on Embedding. That is deliberate — see ADR-0003.
        });

        modelBuilder.Entity<IngestionTraceRecord>(trace =>
        {
            trace.ToTable("ingestion_traces");
            trace.HasKey(t => t.Id);
            trace.Property(t => t.Id).ValueGeneratedNever();
            trace.Property(t => t.PayloadJson).HasColumnType("jsonb").IsRequired();

            // A Trace has no life without the run it recorded.
            trace.HasOne<Document>()
                .WithMany()
                .HasForeignKey(t => t.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);

            trace.HasIndex(t => t.DocumentId);
        });

        modelBuilder.Entity<AskTraceRecord>(trace =>
        {
            trace.ToTable("ask_traces");
            trace.HasKey(t => t.Id);
            trace.Property(t => t.Id).ValueGeneratedNever();
            trace.Property(t => t.Question).HasMaxLength(4000).IsRequired();
            trace.Property(t => t.ConversationId).HasMaxLength(128);
            trace.Property(t => t.PayloadJson).HasColumnType("jsonb").IsRequired();

            trace.HasIndex(t => t.CreatedAt);
        });

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(ToSnakeCase(property.Name));
            }
        }
    }

    private static string ToSnakeCase(string name)
    {
        var builder = new System.Text.StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(name[i]));
        }

        return builder.ToString();
    }
}
