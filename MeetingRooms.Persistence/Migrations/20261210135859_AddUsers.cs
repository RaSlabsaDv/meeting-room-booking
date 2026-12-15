using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace MeetingRooms.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUsers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "UserId",
                table: "bookings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:IdentitySequenceOptions", "'6', '1', '', '', 'False', '1'")
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "users",
                columns: new[] { "Id", "Email", "PasswordHash", "Role" },
                values: new object[,]
                {
                    { 1, "admin@test.com", "AQAAAAIAAYagAAAAECEuFqOOiDKU9JMJkRNettxeXTrOqwht8uuOoRlEWsnelcb07FOXB2sODskud2KcTA==", "Admin" },
                    { 2, "user1@test.com", "AQAAAAIAAYagAAAAELg7MRG0eMk1Hzclk36glGDnRJQvIjpDNfT3gf+3sEESwNTFPLDQVWrKlYOwWEjpcQ==", "User" },
                    { 3, "user2@test.com", "AQAAAAIAAYagAAAAEKBGPOA4siEUlOvgdhZ7TxOVVhnsqqZDmNfvv7gXN5GjZJ1ynapv7Fp3EcsZkiJLOw==", "User" },
                    { 4, "user3@test.com", "AQAAAAIAAYagAAAAEHWgB7o7/H0bedaaAOoOyU0s6GdP0hyWxlwZWevwjC/kSB/9OP2ikkBDeiV9m1qPEw==", "User" },
                    { 5, "user4@test.com", "AQAAAAIAAYagAAAAEDQ2edsVQcSFTKTCqq9Ig65io7IWG52A0vwRRJcBqtTMVoNi5LeL/U3TvHxcimxtaQ==", "User" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_bookings_UserId",
                table: "bookings",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_users_Email",
                table: "users",
                column: "Email",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_bookings_users_UserId",
                table: "bookings",
                column: "UserId",
                principalTable: "users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_bookings_users_UserId",
                table: "bookings");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropIndex(
                name: "IX_bookings_UserId",
                table: "bookings");

            migrationBuilder.DropColumn(
                name: "UserId",
                table: "bookings");
        }
    }
}
