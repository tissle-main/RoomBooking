using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomBooking.Data.Migrations;

/// <inheritdoc />
public partial class _20261203104858_AddPaymentCurrencyConversion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "AmountTarget",
            table: "PaymentAttempts",
            type: "decimal(18,2)",
            precision: 18,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<decimal>(
            name: "ExchangeRate",
            table: "PaymentAttempts",
            type: "decimal(28,12)",
            precision: 28,
            scale: 12,
            nullable: false,
            defaultValue: 0m);

        migrationBuilder.AddColumn<DateOnly>(
            name: "ExchangeRateDate",
            table: "PaymentAttempts",
            type: "date",
            nullable: false,
            defaultValue: new DateOnly(1, 1, 1));

        migrationBuilder.AddColumn<string>(
            name: "ExchangeRateSource",
            table: "PaymentAttempts",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: false,
            defaultValue: "");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AmountTarget",
            table: "PaymentAttempts");

        migrationBuilder.DropColumn(
            name: "ExchangeRate",
            table: "PaymentAttempts");

        migrationBuilder.DropColumn(
            name: "ExchangeRateDate",
            table: "PaymentAttempts");

        migrationBuilder.DropColumn(
            name: "ExchangeRateSource",
            table: "PaymentAttempts");
    }
}
