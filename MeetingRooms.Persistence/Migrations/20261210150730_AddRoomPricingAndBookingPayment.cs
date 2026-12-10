using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRooms.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRoomPricingAndBookingPayment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PricePerHourEur",
                table: "rooms",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PaymentExpiresAt",
                table: "bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PriceEur",
                table: "bookings",
                type: "numeric(10,2)",
                precision: 10,
                scale: 2,
                nullable: true);

            migrationBuilder.UpdateData(
                table: "rooms",
                keyColumn: "Id",
                keyValue: 1,
                column: "PricePerHourEur",
                value: null);

            migrationBuilder.UpdateData(
                table: "rooms",
                keyColumn: "Id",
                keyValue: 2,
                column: "PricePerHourEur",
                value: 20.00m);

            migrationBuilder.UpdateData(
                table: "rooms",
                keyColumn: "Id",
                keyValue: 3,
                column: "PricePerHourEur",
                value: 35.50m);

            migrationBuilder.UpdateData(
                table: "rooms",
                keyColumn: "Id",
                keyValue: 4,
                column: "PricePerHourEur",
                value: null);

            migrationBuilder.AddCheckConstraint(
                name: "ck_rooms_price_positive",
                table: "rooms",
                sql: "\"PricePerHourEur\" IS NULL OR \"PricePerHourEur\" > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_rooms_price_positive",
                table: "rooms");

            migrationBuilder.DropColumn(
                name: "PricePerHourEur",
                table: "rooms");

            migrationBuilder.DropColumn(
                name: "PaymentExpiresAt",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "PriceEur",
                table: "bookings");
        }
    }
}
