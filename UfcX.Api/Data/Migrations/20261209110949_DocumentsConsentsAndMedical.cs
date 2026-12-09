using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UfcX.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class DocumentsConsentsAndMedical : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "documents",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    member_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    storage_key = table.Column<string>(type: "text", nullable: false),
                    original_filename = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    size_bytes = table.Column<int>(type: "integer", nullable: false),
                    sha256 = table.Column<string>(type: "character(64)", nullable: true),
                    uploaded_by_user_id = table.Column<long>(type: "bigint", nullable: false),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_documents", x => x.id);
                    table.UniqueConstraint("ak_documents_club_id_id", x => new { x.club_id, x.id });
                    table.UniqueConstraint("ak_documents_club_id_member_id_id_kind", x => new { x.club_id, x.member_id, x.id, x.kind });
                    table.CheckConstraint("ck_documents_content_type", "content_type IN ('image/jpeg','image/png','image/webp','image/heic','image/heif','application/pdf')");
                    table.CheckConstraint("ck_documents_kind", "kind IN ('member_consent','guardian_consent','medical_exam')");
                    table.CheckConstraint("ck_documents_size", "size_bytes > 0 AND size_bytes <= 20971520");
                    table.ForeignKey(
                        name: "fk_documents_app_users_uploaded_by_user_id",
                        column: x => x.uploaded_by_user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_documents_members_club_id_member_id",
                        columns: x => new { x.club_id, x.member_id },
                        principalTable: "members",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "medical_exams",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    member_id = table.Column<long>(type: "bigint", nullable: false),
                    performed_on = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: false),
                    document_id = table.Column<long>(type: "bigint", nullable: true),
                    document_kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false, computedColumnSql: "'medical_exam'::varchar(30)", stored: true),
                    recorded_by_user_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_medical_exams", x => x.id);
                    table.CheckConstraint("ck_medical_exams_valid_after_performed", "valid_until > performed_on");
                    table.ForeignKey(
                        name: "fk_medical_exams_app_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_medical_exams_members_club_id_member_id",
                        columns: x => new { x.club_id, x.member_id },
                        principalTable: "members",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "member_consents",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    member_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    signed_on = table.Column<DateOnly>(type: "date", nullable: false),
                    signed_by_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    revoked_on = table.Column<DateOnly>(type: "date", nullable: true),
                    document_id = table.Column<long>(type: "bigint", nullable: true),
                    document_kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false, computedColumnSql: "CASE kind WHEN 'member' THEN 'member_consent' ELSE 'guardian_consent' END", stored: true),
                    recorded_by_user_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_member_consents", x => x.id);
                    table.CheckConstraint("ck_member_consents_guardian_signer", "kind = 'member' OR signed_by_name IS NOT NULL");
                    table.CheckConstraint("ck_member_consents_kind", "kind IN ('member','guardian')");
                    table.CheckConstraint("ck_member_consents_revoked_after_signed", "revoked_on IS NULL OR revoked_on >= signed_on");
                    table.ForeignKey(
                        name: "fk_member_consents_app_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_member_consents_members_club_id_member_id",
                        columns: x => new { x.club_id, x.member_id },
                        principalTable: "members",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_documents_member_id",
                table: "documents",
                column: "member_id");

            migrationBuilder.CreateIndex(
                name: "ix_documents_storage_key",
                table: "documents",
                column: "storage_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_documents_uploaded_by_user_id",
                table: "documents",
                column: "uploaded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_medical_exams_club_id_member_id",
                table: "medical_exams",
                columns: new[] { "club_id", "member_id" });

            migrationBuilder.CreateIndex(
                name: "ix_medical_exams_member_id_performed_on",
                table: "medical_exams",
                columns: new[] { "member_id", "performed_on" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_medical_exams_member_id_valid_until",
                table: "medical_exams",
                columns: new[] { "member_id", "valid_until" });

            migrationBuilder.CreateIndex(
                name: "ix_medical_exams_recorded_by_user_id",
                table: "medical_exams",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_member_consents_club_id_member_id",
                table: "member_consents",
                columns: new[] { "club_id", "member_id" });

            migrationBuilder.CreateIndex(
                name: "ix_member_consents_member_id",
                table: "member_consents",
                column: "member_id");

            migrationBuilder.CreateIndex(
                name: "ix_member_consents_recorded_by_user_id",
                table: "member_consents",
                column: "recorded_by_user_id");

            migrationBuilder.Sql("""
                ALTER TABLE member_consents
                    ADD CONSTRAINT fk_member_consents_document
                    FOREIGN KEY (club_id, member_id, document_id, document_kind)
                    REFERENCES documents (club_id, member_id, id, kind);

                ALTER TABLE medical_exams
                    ADD CONSTRAINT fk_medical_exams_document
                    FOREIGN KEY (club_id, member_id, document_id, document_kind)
                    REFERENCES documents (club_id, member_id, id, kind);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "documents");

            migrationBuilder.DropTable(
                name: "medical_exams");

            migrationBuilder.DropTable(
                name: "member_consents");

            migrationBuilder.Sql("""
                ALTER TABLE medical_exams DROP CONSTRAINT IF EXISTS fk_medical_exams_document;
                ALTER TABLE member_consents DROP CONSTRAINT IF EXISTS fk_member_consents_document;
                """);
        }
    }
}
