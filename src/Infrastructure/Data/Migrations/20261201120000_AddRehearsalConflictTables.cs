using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CuMusicClub.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    [Migration("20261201120000_AddRehearsalConflictTables")]
    public partial class AddRehearsalConflictTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "room_busy_slot",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    start_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    end_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    title = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_room_busy_slot", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rehearsal_conflict_notification",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    booking_id = table.Column<Guid>(type: "uuid", nullable: false),
                    notified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rehearsal_conflict_notification", x => x.id);
                    table.ForeignKey(
                        name: "FK_rehearsal_conflict_notification_rehearsal_booking_booking_id",
                        column: x => x.booking_id,
                        principalTable: "rehearsal_booking",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "idx_room_busy_slot_range",
                table: "room_busy_slot",
                columns: new[] { "start_at", "end_at" });

            migrationBuilder.CreateIndex(
                name: "rehearsal_conflict_notification_booking_unique",
                table: "rehearsal_conflict_notification",
                column: "booking_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "rehearsal_conflict_notification");

            migrationBuilder.DropTable(
                name: "room_busy_slot");
        }
    }
}
