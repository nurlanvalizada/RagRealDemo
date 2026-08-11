using Microsoft.EntityFrameworkCore;
using RagRealDemo.Core.Configuration;
using RagRealDemo.Core.Documents;

namespace RagRealDemo.Core.Persistence;

public sealed class RagDbContext(DbContextOptions<RagDbContext> options) : DbContext(options)
{
    public DbSet<Document> Documents => Set<Document>();

    public DbSet<Chunk> Chunks => Set<Chunk>();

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
