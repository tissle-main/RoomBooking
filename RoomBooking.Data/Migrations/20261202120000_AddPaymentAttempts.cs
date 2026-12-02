using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RoomBooking.Data;

#nullable disable

namespace RoomBooking.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261202120000_AddPaymentAttempts")]
public partial class _20261202120000_AddPaymentAttempts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "PaymentAttempts",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                BookingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ProviderPaymentId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                Status = table.Column<int>(type: "int", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                FailureReason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PaymentAttempts", x => x.Id);
                table.ForeignKey(
                    name: "FK_PaymentAttempts_Bookings_BookingId",
                    column: x => x.BookingId,
                    principalTable: "Bookings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "PaymentWebhookEvents",
            columns: table => new
            {
                ProviderEventId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                PaymentAttemptId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Type = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Outcome = table.Column<int>(type: "int", nullable: false),
                ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PaymentWebhookEvents", x => x.ProviderEventId);
                table.ForeignKey(
                    name: "FK_PaymentWebhookEvents_PaymentAttempts_PaymentAttemptId",
                    column: x => x.PaymentAttemptId,
                    principalTable: "PaymentAttempts",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PaymentAttempts_BookingId",
            table: "PaymentAttempts",
            column: "BookingId");

        migrationBuilder.CreateIndex(
            name: "IX_PaymentAttempts_ProviderPaymentId",
            table: "PaymentAttempts",
            column: "ProviderPaymentId",
            unique: true,
            filter: "[ProviderPaymentId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_PaymentWebhookEvents_PaymentAttemptId",
            table: "PaymentWebhookEvents",
            column: "PaymentAttemptId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "PaymentWebhookEvents");
        migrationBuilder.DropTable(name: "PaymentAttempts");
    }
}
