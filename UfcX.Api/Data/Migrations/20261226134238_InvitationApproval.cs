using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UfcX.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class InvitationApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "approved_at",
                table: "invitations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "approved_by_user_id",
                table: "invitations",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_invitations_approved_by_user_id",
                table: "invitations",
                column: "approved_by_user_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_invitations_approved_pair",
                table: "invitations",
                sql: "(approved_at IS NULL) = (approved_by_user_id IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_invitations_app_users_approved_by_user_id",
                table: "invitations",
                column: "approved_by_user_id",
                principalTable: "app_users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_invitations_app_users_approved_by_user_id",
                table: "invitations");

            migrationBuilder.DropIndex(
                name: "ix_invitations_approved_by_user_id",
                table: "invitations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_invitations_approved_pair",
                table: "invitations");

            migrationBuilder.DropColumn(
                name: "approved_at",
                table: "invitations");

            migrationBuilder.DropColumn(
                name: "approved_by_user_id",
                table: "invitations");
        }
    }
}
