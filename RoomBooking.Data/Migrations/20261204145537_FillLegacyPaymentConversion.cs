using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomBooking.Data.Migrations;

/// <inheritdoc />
public partial class _20261204145537_FillLegacyPaymentConversion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "ExchangeRateSource",
            table: "PaymentAttempts",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "nvarchar(50)",
            oldMaxLength: 50);

        migrationBuilder.AlterColumn<DateOnly>(
            name: "ExchangeRateDate",
            table: "PaymentAttempts",
            type: "date",
            nullable: true,
            oldClrType: typeof(DateOnly),
            oldType: "date");

        migrationBuilder.AlterColumn<decimal>(
            name: "ExchangeRate",
            table: "PaymentAttempts",
            type: "decimal(28,12)",
            precision: 28,
            scale: 12,
            nullable: true,
            oldClrType: typeof(decimal),
            oldType: "decimal(28,12)",
            oldPrecision: 28,
            oldScale: 12);

        migrationBuilder.AlterColumn<decimal>(
            name: "AmountTarget",
            table: "PaymentAttempts",
            type: "decimal(18,2)",
            precision: 18,
            scale: 2,
            nullable: true,
            oldClrType: typeof(decimal),
            oldType: "decimal(18,2)",
            oldPrecision: 18,
            oldScale: 2);

        //AddPaymentCurrencyConversion gave attempts created before it a rate of 0, an amount in EUR of 0.00, the date 0001-01-01
        //and an empty source; every attempt created since has a source. A payment in EUR needs no rate: it gets the conversion
        //EUR -> EUR that a new attempt gets (CurrencyConversion.IdentitySource, dated the day the attempt was created).
        migrationBuilder.Sql(
            """
            UPDATE [PaymentAttempts]
            SET [ExchangeRate] = 1,
                [AmountTarget] = [Amount],
                [ExchangeRateDate] = CAST([CreatedAt] AS date),
                [ExchangeRateSource] = N'Identity'
            WHERE [ExchangeRateSource] = N'' AND [Currency] = N'EUR';
            """
        );
        //For another currency the rate of that day was never stored, so the amount in EUR is unknown: null, not zero.
        migrationBuilder.Sql(
            """
            UPDATE [PaymentAttempts]
            SET [ExchangeRate] = NULL,
                [AmountTarget] = NULL,
                [ExchangeRateDate] = NULL,
                [ExchangeRateSource] = NULL
            WHERE [ExchangeRateSource] = N'';
            """
        );

        migrationBuilder.AddCheckConstraint(
            name: "CK_PaymentAttempts_Conversion_WholeOrNone",
            table: "PaymentAttempts",
            sql: "([AmountTarget] IS NULL AND [ExchangeRate] IS NULL AND [ExchangeRateDate] IS NULL AND [ExchangeRateSource] IS NULL) OR ([AmountTarget] IS NOT NULL AND [ExchangeRate] IS NOT NULL AND [ExchangeRateDate] IS NOT NULL AND [ExchangeRateSource] IS NOT NULL)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_PaymentAttempts_Conversion_WholeOrNone",
            table: "PaymentAttempts");

        migrationBuilder.AlterColumn<string>(
            name: "ExchangeRateSource",
            table: "PaymentAttempts",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "nvarchar(50)",
            oldMaxLength: 50,
            oldNullable: true);

        migrationBuilder.AlterColumn<DateOnly>(
            name: "ExchangeRateDate",
            table: "PaymentAttempts",
            type: "date",
            nullable: false,
            defaultValue: new DateOnly(1, 1, 1),
            oldClrType: typeof(DateOnly),
            oldType: "date",
            oldNullable: true);

        migrationBuilder.AlterColumn<decimal>(
            name: "ExchangeRate",
            table: "PaymentAttempts",
            type: "decimal(28,12)",
            precision: 28,
            scale: 12,
            nullable: false,
            defaultValue: 0m,
            oldClrType: typeof(decimal),
            oldType: "decimal(28,12)",
            oldPrecision: 28,
            oldScale: 12,
            oldNullable: true);

        migrationBuilder.AlterColumn<decimal>(
            name: "AmountTarget",
            table: "PaymentAttempts",
            type: "decimal(18,2)",
            precision: 18,
            scale: 2,
            nullable: false,
            defaultValue: 0m,
            oldClrType: typeof(decimal),
            oldType: "decimal(18,2)",
            oldPrecision: 18,
            oldScale: 2,
            oldNullable: true);
    }
}
