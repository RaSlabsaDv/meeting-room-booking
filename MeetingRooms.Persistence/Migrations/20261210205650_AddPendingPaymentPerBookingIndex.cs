using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRooms.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPendingPaymentPerBookingIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ux_payments_booking_pending",
                table: "payments",
                column: "BookingId",
                unique: true,
                filter: "\"Status\" = 'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_payments_booking_pending",
                table: "payments");
        }
    }
}
