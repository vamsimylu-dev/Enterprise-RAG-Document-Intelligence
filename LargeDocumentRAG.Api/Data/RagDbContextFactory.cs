using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LargeDocumentRAG.Api.Data;

public sealed class RagDbContextFactory : IDesignTimeDbContextFactory<RagDbContext>
{
    public RagDbContext CreateDbContext(string[] args)
    {
        string connection = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
            ?? "Host=localhost;Port=5432;Database=large_document_rag;Username=postgres;";
        DbContextOptionsBuilder<RagDbContext> builder = new();
        builder.UseNpgsql(connection, npgsql => npgsql.UseVector());
        return new RagDbContext(builder.Options);
    }
}
