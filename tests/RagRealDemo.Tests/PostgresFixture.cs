using Microsoft.EntityFrameworkCore;
using RagRealDemo.Core.Persistence;
using Testcontainers.PostgreSql;

namespace RagRealDemo.Tests;

/// <summary>
/// A real Postgres with pgvector, shared across the integration tests. The vector column
/// type, the cosine-distance operator and the cascade delete are all database behaviour —
/// none of it can be verified against an in-memory provider.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("pgvector/pgvector:0.8.2-pg18")
        .WithDatabase("ragtests")
        .WithUsername("rag")
        .WithPassword("rag")
        .Build();

    public string ConnectionString => _container.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var db = CreateContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync() => await _container.DisposeAsync();

    public RagDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<RagDbContext>()
            .UseNpgsql(ConnectionString, npgsql => npgsql.UseVector())
            .Options;

        return new RagDbContext(options);
    }
}

[CollectionDefinition(nameof(PostgresCollection))]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>;
