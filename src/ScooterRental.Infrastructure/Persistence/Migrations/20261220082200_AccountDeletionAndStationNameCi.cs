using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ScooterRental.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountDeletionAndStationNameCi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // название станции уникально без учёта регистра: «Центр» и «центр» — одна станция (QA-05)
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_stations_name_ci ON stations (upper(\"Name\"));");

            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_phone",
                table: "accounts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_status",
                table: "accounts");

            migrationBuilder.AlterColumn<string>(
                name: "Phone",
                table: "accounts",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16);

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_phone",
                table: "accounts",
                sql: "\"Status\" = 'Deleted' OR \"Phone\" ~ '^\\+79[0-9]{9}$'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_status",
                table: "accounts",
                sql: "\"Status\" IN ('PendingPhone', 'Active', 'Blocked', 'Deleted')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_stations_name_ci;");

            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_phone",
                table: "accounts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_accounts_status",
                table: "accounts");

            migrationBuilder.AlterColumn<string>(
                name: "Phone",
                table: "accounts",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(40)",
                oldMaxLength: 40);

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_phone",
                table: "accounts",
                sql: "\"Phone\" ~ '^\\+79[0-9]{9}$'");

            migrationBuilder.AddCheckConstraint(
                name: "ck_accounts_status",
                table: "accounts",
                sql: "\"Status\" IN ('PendingPhone', 'Active', 'Blocked')");
        }
    }
}
