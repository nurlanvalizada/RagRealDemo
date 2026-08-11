using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RagRealDemo.Core.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TraceStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ask_traces",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    question = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    conversation_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ask_traces", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ingestion_traces",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ingestion_traces", x => x.id);
                    table.ForeignKey(
                        name: "FK_ingestion_traces_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ask_traces_created_at",
                table: "ask_traces",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_ingestion_traces_document_id",
                table: "ingestion_traces",
                column: "document_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ask_traces");

            migrationBuilder.DropTable(
                name: "ingestion_traces");
        }
    }
}
