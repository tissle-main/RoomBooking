using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RoomBooking.Data;

#nullable disable

namespace RoomBooking.Data.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261201160000_AddBookingPaymentTime")]
public partial class _20261201160000_AddBookingPaymentTime : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "PaymentTime",
            table: "Bookings",
            type: "datetime2",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PaymentTime",
            table: "Bookings");
    }
}
