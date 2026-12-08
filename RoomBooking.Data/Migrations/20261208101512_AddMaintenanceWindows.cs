using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomBooking.Data.Migrations;

/// <inheritdoc />
public partial class _20261208101512_AddMaintenanceWindows : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MaintenanceWindows",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                ExternalId = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                StartTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                EndTime = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ImportedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MaintenanceWindows", x => x.Id);
                table.ForeignKey(
                    name: "FK_MaintenanceWindows_Rooms_RoomId",
                    column: x => x.RoomId,
                    principalTable: "Rooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MaintenanceWindows_ExternalId",
            table: "MaintenanceWindows",
            column: "ExternalId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MaintenanceWindows_RoomId_StartTime_EndTime",
            table: "MaintenanceWindows",
            columns: new[] { "RoomId", "StartTime", "EndTime" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MaintenanceWindows");
    }
}
