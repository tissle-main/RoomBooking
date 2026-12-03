using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomBooking.Data.Migrations;

/// <inheritdoc />
public partial class _20261203085903_AddPendingPaymentAttemptIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        //Parallel pay requests could leave several pending attempts for one booking. Keep the newest one pending, so the
        //unique index can be created; a provider success for an older one is still applied by the webhook.
        migrationBuilder.Sql(
            """
            WITH Ranked AS (
                SELECT Status, CompletedAt, FailureReason,
                       ROW_NUMBER() OVER (PARTITION BY BookingId ORDER BY CreatedAt DESC, Id DESC) AS RowNumber
                FROM PaymentAttempts
                WHERE Status = 0
            )
            UPDATE Ranked
            SET Status = 2,
                CompletedAt = SYSUTCDATETIME(),
                FailureReason = N'Superseded by a newer pending attempt of the same booking.'
            WHERE RowNumber > 1;
            """
        );
        migrationBuilder.CreateIndex(
            name: "IX_PaymentAttempts_BookingId_Pending",
            table: "PaymentAttempts",
            column: "BookingId",
            unique: true,
            filter: "[Status] = 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_PaymentAttempts_BookingId_Pending",
            table: "PaymentAttempts");
    }
}
