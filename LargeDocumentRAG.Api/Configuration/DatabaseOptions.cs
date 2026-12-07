namespace LargeDocumentRAG.Api.Configuration;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    public bool AutoMigrateJson { get; set; }
    public Guid? LegacyTenantId { get; set; }
    public int IndexingWorkerCount { get; set; } = 2;
    public int IndexingPollSeconds { get; set; } = 2;
    public int IndexingMaxAttempts { get; set; } = 3;
    public int IndexingRetryDelaySeconds { get; set; } = 10;
}
