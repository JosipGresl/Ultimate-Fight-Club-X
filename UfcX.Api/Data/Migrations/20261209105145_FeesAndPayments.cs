using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UfcX.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FeesAndPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fee_plans",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    min_sports = table.Column<short>(type: "smallint", nullable: false),
                    max_sports = table.Column<short>(type: "smallint", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    currency = table.Column<string>(type: "character(3)", nullable: false, defaultValue: "EUR"),
                    period_months = table.Column<short>(type: "smallint", nullable: false, defaultValue: (short)1),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fee_plans", x => x.id);
                    table.UniqueConstraint("ak_fee_plans_club_id_id", x => new { x.club_id, x.id });
                    table.CheckConstraint("ck_fee_plans_amount", "amount > 0");
                    table.CheckConstraint("ck_fee_plans_max_sports", "max_sports IS NULL OR max_sports >= min_sports");
                    table.CheckConstraint("ck_fee_plans_min_sports", "min_sports >= 1");
                    table.CheckConstraint("ck_fee_plans_period_months", "period_months > 0");
                    table.CheckConstraint("ck_fee_plans_valid_range", "valid_until IS NULL OR valid_until >= valid_from");
                    table.ForeignKey(
                        name: "fk_fee_plans_clubs_club_id",
                        column: x => x.club_id,
                        principalTable: "clubs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    membership_period_id = table.Column<long>(type: "bigint", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    currency = table.Column<string>(type: "character(3)", nullable: false, defaultValue: "EUR"),
                    method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    provider = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    provider_payment_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    status = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false, defaultValue: "pending"),
                    paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    payer_user_id = table.Column<long>(type: "bigint", nullable: true),
                    recorded_by_user_id = table.Column<long>(type: "bigint", nullable: true),
                    failure_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payments", x => x.id);
                    table.CheckConstraint("ck_payments_amount", "amount > 0");
                    table.CheckConstraint("ck_payments_card_needs_provider", "method <> 'card' OR provider IS NOT NULL");
                    table.CheckConstraint("ck_payments_cash_needs_recorder", "method <> 'cash' OR recorded_by_user_id IS NOT NULL");
                    table.CheckConstraint("ck_payments_method", "method IN ('card','cash','bank_transfer')");
                    table.CheckConstraint("ck_payments_paid_needs_time", "status NOT IN ('succeeded','refunded') OR paid_at IS NOT NULL");
                    table.CheckConstraint("ck_payments_status", "status IN ('pending','succeeded','failed','cancelled','refunded')");
                    table.ForeignKey(
                        name: "fk_payments_app_users_payer_user_id",
                        column: x => x.payer_user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_app_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalTable: "app_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "membership_periods",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    club_id = table.Column<long>(type: "bigint", nullable: false),
                    member_id = table.Column<long>(type: "bigint", nullable: false),
                    plan_id = table.Column<long>(type: "bigint", nullable: false),
                    sports_count = table.Column<short>(type: "smallint", nullable: false),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_until = table.Column<DateOnly>(type: "date", nullable: false),
                    amount_due = table.Column<decimal>(type: "numeric(12,2)", nullable: false),
                    currency = table.Column<string>(type: "character(3)", nullable: false, defaultValue: "EUR"),
                    status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false, defaultValue: "pending"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_membership_periods", x => x.id);
                    table.UniqueConstraint("ak_membership_periods_club_id_id", x => new { x.club_id, x.id });
                    table.UniqueConstraint("ak_membership_periods_club_id_id_amount_due_currency", x => new { x.club_id, x.id, x.amount_due, x.currency });
                    table.CheckConstraint("ck_membership_periods_amount_due", "amount_due >= 0");
                    table.CheckConstraint("ck_membership_periods_sports_count", "sports_count >= 1");
                    table.CheckConstraint("ck_membership_periods_status", "status IN ('pending','paid','cancelled')");
                    table.CheckConstraint("ck_membership_periods_valid_range", "valid_until >= valid_from");
                    table.ForeignKey(
                        name: "fk_membership_periods_fee_plans_club_id_plan_id",
                        columns: x => new { x.club_id, x.plan_id },
                        principalTable: "fee_plans",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_membership_periods_members_club_id_member_id",
                        columns: x => new { x.club_id, x.member_id },
                        principalTable: "members",
                        principalColumns: new[] { "club_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_provider_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    provider = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    event_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    event_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payment_id = table.Column<long>(type: "bigint", nullable: true),
                    payload = table.Column<string>(type: "jsonb", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    processed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    processing_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_provider_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_payment_provider_events_payments_payment_id",
                        column: x => x.payment_id,
                        principalTable: "payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_membership_periods_club_id_member_id",
                table: "membership_periods",
                columns: new[] { "club_id", "member_id" });

            migrationBuilder.CreateIndex(
                name: "ix_membership_periods_club_id_plan_id",
                table: "membership_periods",
                columns: new[] { "club_id", "plan_id" });

            migrationBuilder.CreateIndex(
                name: "ix_membership_periods_member_id_valid_until",
                table: "membership_periods",
                columns: new[] { "member_id", "valid_until" },
                filter: "status = 'paid'");

            migrationBuilder.CreateIndex(
                name: "ix_payment_provider_events_payment_id",
                table: "payment_provider_events",
                column: "payment_id");

            migrationBuilder.CreateIndex(
                name: "ix_payment_provider_events_provider_event_id",
                table: "payment_provider_events",
                columns: new[] { "provider", "event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_payer_user_id",
                table: "payments",
                column: "payer_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_provider_provider_payment_id",
                table: "payments",
                columns: new[] { "provider", "provider_payment_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_recorded_by_user_id",
                table: "payments",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_payments_one_open_per_period",
                table: "payments",
                column: "membership_period_id",
                unique: true,
                filter: "status IN ('pending','succeeded')");

            migrationBuilder.Sql("""
                CREATE EXTENSION IF NOT EXISTS btree_gist;

                ALTER TABLE fee_plans
                    ADD CONSTRAINT ex_fee_plans_no_overlap
                    EXCLUDE USING gist (
                        club_id WITH =,
                        int4range(min_sports, COALESCE(max_sports, 1000), '[]') WITH &&,
                        daterange(valid_from, valid_until, '[]') WITH &&
                    );

                ALTER TABLE membership_periods
                    ADD CONSTRAINT ex_membership_periods_no_overlap
                    EXCLUDE USING gist (
                        member_id WITH =,
                        daterange(valid_from, valid_until, '[]') WITH &&
                    ) WHERE (status <> 'cancelled');

                ALTER TABLE payments
                    ADD CONSTRAINT fk_payments_period_amount
                    FOREIGN KEY (club_id, membership_period_id, amount, currency)
                    REFERENCES membership_periods (club_id, id, amount_due, currency);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "membership_periods");

            migrationBuilder.DropTable(
                name: "payment_provider_events");

            migrationBuilder.DropTable(
                name: "fee_plans");

            migrationBuilder.DropTable(
                name: "payments");

            migrationBuilder.Sql("""
                ALTER TABLE payments DROP CONSTRAINT IF EXISTS fk_payments_period_amount;
                ALTER TABLE membership_periods DROP CONSTRAINT IF EXISTS ex_membership_periods_no_overlap;
                ALTER TABLE fee_plans DROP CONSTRAINT IF EXISTS ex_fee_plans_no_overlap;
                """);
        }
    }
}
