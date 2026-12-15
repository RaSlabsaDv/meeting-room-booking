using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRooms.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequireMinimumRoomPrice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Fails on purpose if a room is priced below 1.00 EUR per hour: such a price has to be corrected by hand.
            migrationBuilder.DropCheckConstraint(
                name: "ck_rooms_price_positive",
                table: "rooms");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rooms_price_minimum",
                table: "rooms",
                sql: "\"PricePerHourEur\" IS NULL OR \"PricePerHourEur\" >= 1.00");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_rooms_price_minimum",
                table: "rooms");

            migrationBuilder.AddCheckConstraint(
                name: "ck_rooms_price_positive",
                table: "rooms",
                sql: "\"PricePerHourEur\" IS NULL OR \"PricePerHourEur\" > 0");
        }
    }
}
