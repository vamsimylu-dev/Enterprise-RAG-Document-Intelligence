using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LargeDocumentRAG.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentEmbeddingVectorIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_document_chunks_Embedding",
                table: "document_chunks",
                column: "Embedding")
                .Annotation("Npgsql:IndexMethod", "hnsw")
                .Annotation("Npgsql:IndexOperators", new[] { "vector_cosine_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_document_chunks_Embedding",
                table: "document_chunks");
        }
    }
}
