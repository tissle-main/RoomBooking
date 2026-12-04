using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomBooking.Data.Migrations;

/// <inheritdoc />
public partial class _20261204071410_AddSucceededPaymentCompletedAtIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_PaymentAttempts_CompletedAt_Succeeded",
            table: "PaymentAttempts",
            column: "CompletedAt",
            filter: "[Status] = 1");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_PaymentAttempts_CompletedAt_Succeeded",
            table: "PaymentAttempts");
    }
}
