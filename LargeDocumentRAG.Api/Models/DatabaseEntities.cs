using Pgvector;

namespace LargeDocumentRAG.Api.Models;

public sealed class KnowledgeBaseEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "Default";
    public DateTimeOffset CreatedAt { get; set; }
    public ICollection<DocumentEntity> Documents { get; set; } = new List<DocumentEntity>();
}

public sealed class DocumentEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid KnowledgeBaseId { get; set; }
    public KnowledgeBaseEntity KnowledgeBase { get; set; } = null!;
    public string OriginalFileName { get; set; } = string.Empty;
    public string StoredFileName { get; set; } = string.Empty;
    public string StoragePath { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public DateTimeOffset UploadedAt { get; set; }
    public int PageCount { get; set; }
    public int ChunkCount { get; set; }
    public DocumentStatus Status { get; set; }
    public string? Error { get; set; }
    public ICollection<DocumentChunkEntity> Chunks { get; set; } = new List<DocumentChunkEntity>();
    public ICollection<IndexingJobEntity> IndexingJobs { get; set; } = new List<IndexingJobEntity>();
}

public sealed class DocumentChunkEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid DocumentId { get; set; }
    public DocumentEntity Document { get; set; } = null!;
    public int ChunkNumber { get; set; }
    public int PageNumber { get; set; }
    public string Text { get; set; } = string.Empty;
    public Vector Embedding { get; set; } = null!;
}

public sealed class IndexingJobEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public Guid DocumentId { get; set; }
    public DocumentEntity Document { get; set; } = null!;
    public DocumentStatus Status { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? NextAttemptAt { get; set; }
    public string? Error { get; set; }
}

public sealed class AuthUserEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public bool IsTenantAdmin { get; set; }
    public bool IsBootstrapAccount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public ICollection<RefreshTokenEntity> RefreshTokens { get; set; } = new List<RefreshTokenEntity>();
}

public sealed class RefreshTokenEntity
{
    public string TokenHash { get; set; } = string.Empty;
    public Guid FamilyId { get; set; }
    public Guid UserId { get; set; }
    public AuthUserEntity User { get; set; } = null!;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? ReplacedByTokenHash { get; set; }
}

public sealed class AuthInvitationEntity
{
    public string TokenHash { get; set; } = string.Empty;
    public Guid TenantId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
}
