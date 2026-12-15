using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingRooms.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBookingNoOverlapConstraint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,");

            // Until now expiry was evaluated only at read time, so overdue PendingPayment rows may overlap newer
            // bookings. Store their expiry first, and cancel their open payments in the same statement, as runtime
            // expiration does. Overlaps that remain after this are real double bookings and make the constraint
            // below fail, which must then be resolved by hand.
            migrationBuilder.Sql("""
                WITH expired AS (
                    UPDATE bookings SET "Status" = 'Expired'
                    WHERE "Status" = 'PendingPayment' AND "PaymentExpiresAt" <= now()
                    RETURNING "Id")
                UPDATE payments SET "Status" = 'Cancelled', "CompletedAt" = now()
                WHERE "Status" = 'Pending' AND "BookingId" IN (SELECT "Id" FROM expired);
                """);

            // A safety net under the room lock: at most one Confirmed or PendingPayment booking per room and instant.
            // '[)' makes back-to-back bookings legal. The predicate cannot use now(), so expiry has to be stored in
            // Status (done lazily under the room lock) before a slot counts as free here.
            migrationBuilder.Sql("""
                ALTER TABLE bookings ADD CONSTRAINT ex_bookings_room_no_overlap
                EXCLUDE USING gist ("RoomId" WITH =, tstzrange("Start", "End", '[)') WITH &&)
                WHERE ("Status" IN ('Confirmed', 'PendingPayment'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE bookings DROP CONSTRAINT ex_bookings_room_no_overlap;");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,");
        }
    }
}
