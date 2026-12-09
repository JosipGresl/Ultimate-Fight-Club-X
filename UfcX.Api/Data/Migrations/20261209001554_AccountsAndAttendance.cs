using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UfcX.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AccountsAndAttendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "app_users",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: false),
                    display_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    email_confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_login_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_app_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "group_trainers",
                columns: table => new
                {
                    group_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, computedColumnSql: "'trainer'::varchar(20)", stored: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_group_trainers", x => new { x.group_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_group_trainers_training_groups_club_id_group_id",
                        columns: x => new { x.club_id, x.group_id },
                        principalTable: "training_groups",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "member_user_links",
                columns: table => new
                {
                    member_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    access_as = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_member_user_links", x => new { x.member_id, x.user_id });
                    table.CheckConstraint("ck_member_user_links_access_as", "access_as IN ('member','guardian')");
                    table.ForeignKey(
                        name: "fk_member_user_links_members_club_id_member_id",
                        columns: x => new { x.club_id, x.member_id },
                        principalTable: "members",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "club_user_roles",
                columns: table => new
                {
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_club_user_roles", x => new { x.club_id, x.user_id, x.role });
                    table.CheckConstraint("ck_club_user_roles_role", "role IN ('admin','trainer','member','guardian')");
                    table.ForeignKey(
                        name: "fk_club_user_roles_app_users_user_id",
                        column: x => x.user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_club_user_roles_clubs_club_id",
                        column: x => x.club_id,
                        principalTable: "clubs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invitations",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    member_id = table.Column<long>(type: "bigint", nullable: true),
                    token_hash = table.Column<string>(type: "character(64)", nullable: false),
                    invited_by_user_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    accepted_user_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invitations", x => x.id);
                    table.CheckConstraint("ck_invitations_accepted_pair", "(accepted_at IS NULL) = (accepted_user_id IS NULL)");
                    table.CheckConstraint("ck_invitations_expires_after_created", "expires_at > created_at");
                    table.CheckConstraint("ck_invitations_member_matches_role", "(role IN ('member','guardian')) = (member_id IS NOT NULL)");
                    table.CheckConstraint("ck_invitations_role", "role IN ('admin','trainer','member','guardian')");
                    table.ForeignKey(
                        name: "fk_invitations_app_users_accepted_user_id",
                        column: x => x.accepted_user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invitations_app_users_invited_by_user_id",
                        column: x => x.invited_by_user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invitations_clubs_club_id",
                        column: x => x.club_id,
                        principalTable: "clubs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "training_sessions",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    group_id = table.Column<long>(type: "bigint", nullable: false),
                    trainer_user_id = table.Column<long>(type: "bigint", nullable: true),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_training_sessions", x => x.id);
                    table.UniqueConstraint("ak_training_sessions_club_id_id", x => new { x.club_id, x.id });
                    table.CheckConstraint("ck_training_sessions_end_after_start", "ends_at > starts_at");
                    table.ForeignKey(
                        name: "fk_training_sessions_app_users_trainer_user_id",
                        column: x => x.trainer_user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_training_sessions_training_groups_club_id_group_id",
                        columns: x => new { x.club_id, x.group_id },
                        principalTable: "training_groups",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "attendance",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    session_id = table.Column<long>(type: "bigint", nullable: false),
                    member_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "present"),
                    recorded_by_user_id = table.Column<long>(type: "bigint", nullable: true),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_attendance", x => x.id);
                    table.CheckConstraint("ck_attendance_status", "status IN ('present','absent','excused')");
                    table.ForeignKey(
                        name: "fk_attendance_app_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_attendance_members_club_id_member_id",
                        columns: x => new { x.club_id, x.member_id },
                        principalTable: "members",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_attendance_training_sessions_club_id_session_id",
                        columns: x => new { x.club_id, x.session_id },
                        principalTable: "training_sessions",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_attendance_club_id_member_id",
                table: "attendance",
                columns: new[] { "club_id", "member_id" });

            migrationBuilder.CreateIndex(
                name: "ix_attendance_club_id_session_id",
                table: "attendance",
                columns: new[] { "club_id", "session_id" });

            migrationBuilder.CreateIndex(
                name: "ix_attendance_member_id",
                table: "attendance",
                column: "member_id");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_recorded_by_user_id",
                table: "attendance",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_attendance_session_id_member_id",
                table: "attendance",
                columns: new[] { "session_id", "member_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_club_user_roles_user_id",
                table: "club_user_roles",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_group_trainers_club_id_group_id",
                table: "group_trainers",
                columns: new[] { "club_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_group_trainers_user_id",
                table: "group_trainers",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_invitations_accepted_user_id",
                table: "invitations",
                column: "accepted_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_invitations_club_id",
                table: "invitations",
                column: "club_id");

            migrationBuilder.CreateIndex(
                name: "ix_invitations_invited_by_user_id",
                table: "invitations",
                column: "invited_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_invitations_token_hash",
                table: "invitations",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_member_user_links_club_id_member_id",
                table: "member_user_links",
                columns: new[] { "club_id", "member_id" });

            migrationBuilder.CreateIndex(
                name: "ux_links_one_member_per_self_user",
                table: "member_user_links",
                columns: new[] { "club_id", "user_id" },
                unique: true,
                filter: "access_as = 'member'");

            migrationBuilder.CreateIndex(
                name: "ux_links_one_self_per_member",
                table: "member_user_links",
                column: "member_id",
                unique: true,
                filter: "access_as = 'member'");

            migrationBuilder.CreateIndex(
                name: "ix_training_sessions_club_id_group_id",
                table: "training_sessions",
                columns: new[] { "club_id", "group_id" });

            migrationBuilder.CreateIndex(
                name: "ix_training_sessions_group_id_starts_at",
                table: "training_sessions",
                columns: new[] { "group_id", "starts_at" });

            migrationBuilder.CreateIndex(
                name: "ix_training_sessions_trainer_user_id",
                table: "training_sessions",
                column: "trainer_user_id");

            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX ux_app_users_email ON app_users (lower(email));

                ALTER TABLE group_trainers
                    ADD CONSTRAINT fk_group_trainers_trainer_role
                    FOREIGN KEY (club_id, user_id, role)
                    REFERENCES club_user_roles (club_id, user_id, role);

                ALTER TABLE member_user_links
                    ADD CONSTRAINT fk_member_user_links_role
                    FOREIGN KEY (club_id, user_id, access_as)
                    REFERENCES club_user_roles (club_id, user_id, role);

                ALTER TABLE invitations
                    ADD CONSTRAINT fk_invitations_member
                    FOREIGN KEY (club_id, member_id)
                    REFERENCES members (club_id, id) ON DELETE CASCADE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attendance");

            migrationBuilder.DropTable(
                name: "club_user_roles");

            migrationBuilder.DropTable(
                name: "group_trainers");

            migrationBuilder.DropTable(
                name: "invitations");

            migrationBuilder.DropTable(
                name: "member_user_links");

            migrationBuilder.DropTable(
                name: "training_sessions");

            migrationBuilder.DropTable(
                name: "app_users");

            migrationBuilder.Sql("""
                ALTER TABLE invitations DROP CONSTRAINT IF EXISTS fk_invitations_member;
                ALTER TABLE member_user_links DROP CONSTRAINT IF EXISTS fk_member_user_links_role;
                ALTER TABLE group_trainers DROP CONSTRAINT IF EXISTS fk_group_trainers_trainer_role;
                DROP INDEX IF EXISTS ux_app_users_email;
                """);
        }
    }
}
