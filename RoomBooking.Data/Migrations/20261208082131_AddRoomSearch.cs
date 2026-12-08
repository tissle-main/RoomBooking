using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomBooking.Data.Migrations;

/// <inheritdoc />
public partial class _20261208082131_AddRoomSearch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        //Rooms created before capacities existed get RoomEntityConstaints.DefaultCapacity, which also passes CK_Rooms_Capacity.
        migrationBuilder.AddColumn<int>(
            name: "Capacity",
            table: "Rooms",
            type: "int",
            nullable: false,
            defaultValue: 4);

        migrationBuilder.CreateTable(
            name: "RoomEquipment",
            columns: table => new
            {
                RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Code = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RoomEquipment", x => new { x.RoomId, x.Code });
                table.ForeignKey(
                    name: "FK_RoomEquipment_Rooms_RoomId",
                    column: x => x.RoomId,
                    principalTable: "Rooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.InsertData(
            table: "AspNetRoles",
            columns: new[] { "Id", "ConcurrencyStamp", "Name", "NormalizedName" },
            values: new object[] { new Guid("3b1f6d0e-5c2a-4f87-9e41-8d6a2c7b0f13"), "3b1f6d0e-5c2a-4f87-9e41-8d6a2c7b0f13", "Admin", "ADMIN" });

        migrationBuilder.AddCheckConstraint(
            name: "CK_Rooms_Capacity",
            table: "Rooms",
            sql: "[Capacity] >= 1");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RoomEquipment");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Rooms_Capacity",
            table: "Rooms");

        migrationBuilder.DeleteData(
            table: "AspNetRoles",
            keyColumn: "Id",
            keyValue: new Guid("3b1f6d0e-5c2a-4f87-9e41-8d6a2c7b0f13"));

        migrationBuilder.DropColumn(
            name: "Capacity",
            table: "Rooms");
    }
}
