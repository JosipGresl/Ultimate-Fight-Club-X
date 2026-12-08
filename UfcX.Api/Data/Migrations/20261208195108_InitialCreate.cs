using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UfcX.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "clubs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clubs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "club_settings",
                columns: table => new
                {
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    timezone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValue: "Europe/Zagreb"),
                    currency = table.Column<string>(type: "character(3)", nullable: false, defaultValue: "EUR"),
                    medical_validity_months = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)12),
                    membership_reminder_days = table.Column<short[]>(type: "smallint[]", nullable: false, defaultValueSql: "'{7,1}'"),
                    medical_reminder_days = table.Column<short[]>(type: "smallint[]", nullable: false, defaultValueSql: "'{30,7}'")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_club_settings", x => x.club_id);
                    table.CheckConstraint("ck_club_settings_medical_days", "0 <= ALL (medical_reminder_days)");
                    table.CheckConstraint("ck_club_settings_medical_validity", "medical_validity_months > 0");
                    table.CheckConstraint("ck_club_settings_membership_days", "0 <= ALL (membership_reminder_days)");
                    table.ForeignKey(
                        name: "fk_club_settings_clubs_club_id",
                        column: x => x.club_id,
                        principalTable: "clubs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "members",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    full_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    oib = table.Column<string>(type: "character(11)", nullable: true),
                    date_of_birth = table.Column<DateOnly>(type: "date", nullable: true),
                    joined_on = table.Column<DateOnly>(type: "date", nullable: false),
                    left_on = table.Column<DateOnly>(type: "date", nullable: true),
                    membership_category = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    anonymized_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_members", x => x.id);
                    table.UniqueConstraint("ak_members_club_id_id", x => new { x.club_id, x.id });
                    table.CheckConstraint("ck_members_birth_date_required", "anonymized_at IS NOT NULL OR date_of_birth IS NOT NULL");
                    table.CheckConstraint("ck_members_left_after_joined", "left_on IS NULL OR left_on >= joined_on");
                    table.CheckConstraint("ck_members_oib_format", "oib IS NULL OR oib ~ '^[0-9]{11}$'");
                    table.ForeignKey(
                        name: "fk_members_clubs_club_id",
                        column: x => x.club_id,
                        principalTable: "clubs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sports",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sports", x => x.id);
                    table.UniqueConstraint("ak_sports_club_id_id", x => new { x.club_id, x.id });
                    table.ForeignKey(
                        name: "fk_sports_clubs_club_id",
                        column: x => x.club_id,
                        principalTable: "clubs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "training_groups",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    sport_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_groups", x => x.id);
                    table.UniqueConstraint("ak_training_groups_club_id_id", x => new { x.club_id, x.id });
                    table.ForeignKey(
                        name: "fk_training_groups_sports_club_id_sport_id",
                        columns: x => new { x.club_id, x.sport_id },
                        principalTable: "sports",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "group_memberships",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    group_id = table.Column<long>(type: "bigint", nullable: false),
                    member_id = table.Column<long>(type: "bigint", nullable: false),
                    joined_on = table.Column<DateOnly>(type: "date", nullable: false),
                    left_on = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_group_memberships", x => x.id);
                    table.CheckConstraint("ck_group_memberships_left_after_joined", "left_on IS NULL OR left_on >= joined_on");
                    table.ForeignKey(
                        name: "fk_group_memberships_members_club_id_member_id",
                        columns: x => new { x.club_id, x.member_id },
                        principalTable: "members",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_group_memberships_training_groups_club_id_group_id",
                        columns: x => new { x.club_id, x.group_id },
                        principalTable: "training_groups",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_group_memberships_club_id_group_id",
                table: "group_memberships",
                columns: new[] { "club_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_group_memberships_club_id_member_id",
                table: "group_memberships",
                columns: new[] { "club_id", "member_id" });

            migrationBuilder.CreateIndex(
                name: "ix_group_memberships_member_id",
                table: "group_memberships",
                column: "member_id");

            migrationBuilder.CreateIndex(
                name: "ix_group_memberships_member_id_group_id",
                table: "group_memberships",
                columns: new[] { "member_id", "group_id" },
                unique: true,
                filter: "left_on IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_members_club_id",
                table: "members",
                column: "club_id");

            migrationBuilder.CreateIndex(
                name: "ix_members_club_id_oib",
                table: "members",
                columns: new[] { "club_id", "oib" },
                unique: true,
                filter: "oib IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_sports_club_id_name",
                table: "sports",
                columns: new[] { "club_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_training_groups_club_id_name",
                table: "training_groups",
                columns: new[] { "club_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_training_groups_club_id_sport_id",
                table: "training_groups",
                columns: new[] { "club_id", "sport_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "club_settings");

            migrationBuilder.DropTable(
                name: "group_memberships");

            migrationBuilder.DropTable(
                name: "members");

            migrationBuilder.DropTable(
                name: "training_groups");

            migrationBuilder.DropTable(
                name: "sports");

            migrationBuilder.DropTable(
                name: "clubs");
        }
    }
}
