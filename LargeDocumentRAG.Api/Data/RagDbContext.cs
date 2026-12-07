using LargeDocumentRAG.Api.Models;
using Microsoft.EntityFrameworkCore;
using Pgvector.EntityFrameworkCore;

namespace LargeDocumentRAG.Api.Data;

public sealed class RagDbContext(DbContextOptions<RagDbContext> options) : DbContext(options)
{
    public DbSet<KnowledgeBaseEntity> KnowledgeBases => Set<KnowledgeBaseEntity>();
    public DbSet<DocumentEntity> Documents => Set<DocumentEntity>();
    public DbSet<DocumentChunkEntity> DocumentChunks => Set<DocumentChunkEntity>();
    public DbSet<IndexingJobEntity> IndexingJobs => Set<IndexingJobEntity>();
    public DbSet<AuthUserEntity> AuthUsers => Set<AuthUserEntity>();
    public DbSet<RefreshTokenEntity> RefreshTokens => Set<RefreshTokenEntity>();
    public DbSet<AuthInvitationEntity> AuthInvitations => Set<AuthInvitationEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");
        modelBuilder.Entity<KnowledgeBaseEntity>(entity =>
        {
            entity.ToTable("knowledge_bases");
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => new { item.TenantId, item.Name }).IsUnique();
            entity.Property(item => item.Name).HasMaxLength(200).IsRequired();
        });
        modelBuilder.Entity<DocumentEntity>(entity =>
        {
            entity.ToTable("documents");
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => new { item.TenantId, item.Id });
            entity.Property(item => item.OriginalFileName).HasMaxLength(512).IsRequired();
            entity.Property(item => item.StoredFileName).HasMaxLength(512).IsRequired();
            entity.Property(item => item.StoragePath).HasMaxLength(2048).IsRequired();
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(32);
            entity.HasIndex(item => item.KnowledgeBaseId);
            entity.HasIndex(item => item.Status);
            entity.HasOne(item => item.KnowledgeBase).WithMany(item => item.Documents).HasForeignKey(item => item.KnowledgeBaseId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<DocumentChunkEntity>(entity =>
        {
            entity.ToTable("document_chunks");
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => new { item.TenantId, item.DocumentId });
            entity.Property(item => item.Text).IsRequired();
            entity.Property(item => item.Embedding).HasColumnType("vector(1024)");
            entity.HasIndex(item => item.DocumentId);
            entity.HasIndex(item => item.Embedding)
                .HasMethod("hnsw")
                .HasOperators("vector_cosine_ops");
            entity.HasOne(item => item.Document).WithMany(item => item.Chunks).HasForeignKey(item => item.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<IndexingJobEntity>(entity =>
        {
            entity.ToTable("indexing_jobs");
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => new { item.TenantId, item.DocumentId })
                .IsUnique()
                .HasFilter("\"Status\" IN ('Pending', 'Processing')");
            entity.Property(item => item.Status).HasConversion<string>().HasMaxLength(32);
            entity.HasIndex(item => new { item.DocumentId, item.Status });
            entity.HasOne(item => item.Document).WithMany(item => item.IndexingJobs).HasForeignKey(item => item.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<AuthUserEntity>(entity =>
        {
            entity.ToTable("auth_users");
            entity.HasKey(item => item.Id);
            entity.HasIndex(item => item.NormalizedEmail).IsUnique();
            entity.HasIndex(item => item.IsBootstrapAccount).IsUnique().HasFilter("\"IsBootstrapAccount\" = TRUE");
            entity.HasIndex(item => new { item.TenantId, item.Id });
            entity.Property(item => item.Email).HasMaxLength(320).IsRequired();
            entity.Property(item => item.NormalizedEmail).HasMaxLength(320).IsRequired();
            entity.Property(item => item.PasswordHash).HasMaxLength(512).IsRequired();
        });
        modelBuilder.Entity<RefreshTokenEntity>(entity =>
        {
            entity.ToTable("refresh_tokens");
            entity.HasKey(item => item.TokenHash);
            entity.Property(item => item.TokenHash).HasMaxLength(64);
            entity.Property(item => item.ReplacedByTokenHash).HasMaxLength(64);
            entity.HasIndex(item => new { item.UserId, item.FamilyId });
            entity.HasOne(item => item.User).WithMany(item => item.RefreshTokens).HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<AuthInvitationEntity>(entity =>
        {
            entity.ToTable("auth_invitations");
            entity.HasKey(item => item.TokenHash);
            entity.Property(item => item.TokenHash).HasMaxLength(64);
            entity.Property(item => item.Email).HasMaxLength(320).IsRequired();
            entity.Property(item => item.NormalizedEmail).HasMaxLength(320).IsRequired();
            entity.HasIndex(item => new { item.TenantId, item.NormalizedEmail, item.AcceptedAt });
            entity.HasIndex(item => item.ExpiresAt);
        });
    }
}
