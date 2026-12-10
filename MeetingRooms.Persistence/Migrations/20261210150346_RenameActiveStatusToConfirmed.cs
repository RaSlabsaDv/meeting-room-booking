using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRooms.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RenameActiveStatusToConfirmed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Status is stored as a string, so EF sees no schema change: existing rows are updated by hand.
            migrationBuilder.Sql("""UPDATE bookings SET "Status" = 'Confirmed' WHERE "Status" = 'Active';""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""UPDATE bookings SET "Status" = 'Active' WHERE "Status" = 'Confirmed';""");
        }
    }
}
