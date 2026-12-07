using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LargeDocumentRAG.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantIsolation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_knowledge_bases_Name",
                table: "knowledge_bases");

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "knowledge_bases",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "indexing_jobs",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "documents",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "document_chunks",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_knowledge_bases_TenantId_Name",
                table: "knowledge_bases",
                columns: new[] { "TenantId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_indexing_jobs_TenantId_DocumentId_Status",
                table: "indexing_jobs",
                columns: new[] { "TenantId", "DocumentId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_documents_TenantId_Id",
                table: "documents",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_document_chunks_TenantId_DocumentId",
                table: "document_chunks",
                columns: new[] { "TenantId", "DocumentId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_knowledge_bases_TenantId_Name",
                table: "knowledge_bases");

            migrationBuilder.DropIndex(
                name: "IX_indexing_jobs_TenantId_DocumentId_Status",
                table: "indexing_jobs");

            migrationBuilder.DropIndex(
                name: "IX_documents_TenantId_Id",
                table: "documents");

            migrationBuilder.DropIndex(
                name: "IX_document_chunks_TenantId_DocumentId",
                table: "document_chunks");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "knowledge_bases");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "indexing_jobs");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "document_chunks");

            migrationBuilder.CreateIndex(
                name: "IX_knowledge_bases_Name",
                table: "knowledge_bases",
                column: "Name",
                unique: true);
        }
    }
}
