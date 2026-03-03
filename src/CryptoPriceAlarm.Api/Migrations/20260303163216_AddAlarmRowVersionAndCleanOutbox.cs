using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CryptoPriceAlarm.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddAlarmRowVersionAndCleanOutbox : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Exchange",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "RoutingKey",
                table: "OutboxMessages");

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "Alarms",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Alarms");

            migrationBuilder.AddColumn<string>(
                name: "Exchange",
                table: "OutboxMessages",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "RoutingKey",
                table: "OutboxMessages",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: false,
                defaultValue: "");
        }
    }
}
