using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LargeDocumentRAG.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class EnforceSingleActiveIndexingJob : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_indexing_jobs_TenantId_DocumentId_Status",
                table: "indexing_jobs");

            migrationBuilder.CreateIndex(
                name: "IX_indexing_jobs_TenantId_DocumentId",
                table: "indexing_jobs",
                columns: new[] { "TenantId", "DocumentId" },
                unique: true,
                filter: "\"Status\" IN ('Pending', 'Processing')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_indexing_jobs_TenantId_DocumentId",
                table: "indexing_jobs");

            migrationBuilder.CreateIndex(
                name: "IX_indexing_jobs_TenantId_DocumentId_Status",
                table: "indexing_jobs",
                columns: new[] { "TenantId", "DocumentId", "Status" });
        }
    }
}
