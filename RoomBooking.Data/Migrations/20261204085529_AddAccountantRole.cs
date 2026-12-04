using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomBooking.Data.Migrations;

/// <inheritdoc />
public partial class _20261204085529_AddAccountantRole : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.InsertData(
            table: "AspNetRoles",
            columns: new[] { "Id", "ConcurrencyStamp", "Name", "NormalizedName" },
            values: new object[] { new Guid("70c9a82a-7e54-4222-a7ac-38de6fca92b4"), "70c9a82a-7e54-4222-a7ac-38de6fca92b4", "Accountant", "ACCOUNTANT" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DeleteData(
            table: "AspNetRoles",
            keyColumn: "Id",
            keyValue: new Guid("70c9a82a-7e54-4222-a7ac-38de6fca92b4"));
    }
}
