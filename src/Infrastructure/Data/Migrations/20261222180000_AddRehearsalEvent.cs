using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CuMusicClub.Infrastructure.Data.Migrations
{
    /// <summary>
    /// Таблица репетиций из календаря зала (<c>rehearsal_event</c>) — источник статистики
    /// «репетиции года». Ключ синхронизации — UID события из ICS.
    /// </summary>
    [Migration("20261222180000_AddRehearsalEvent")]
    public partial class AddRehearsalEvent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "rehearsal_event",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    uid = table.Column<string>(type: "text", maxLength: 512, nullable: false),
                    starts_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    ends_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    summary = table.Column<string>(type: "text", maxLength: 1024, nullable: false),
                    title = table.Column<string>(type: "text", maxLength: 512, nullable: true),
                    artist = table.Column<string>(type: "text", maxLength: 512, nullable: true),
                    song_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_club_event = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false,
                        defaultValueSql: "NOW()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rehearsal_event", x => x.id);
                    table.ForeignKey(
                        name: "FK_rehearsal_event_song_song_id",
                        column: x => x.song_id,
                        principalTable: "song",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_rehearsal_event_song_id",
                table: "rehearsal_event",
                column: "song_id");

            migrationBuilder.CreateIndex(
                name: "IX_rehearsal_event_starts_at",
                table: "rehearsal_event",
                column: "starts_at");

            migrationBuilder.CreateIndex(
                name: "IX_rehearsal_event_uid",
                table: "rehearsal_event",
                column: "uid",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "rehearsal_event");
        }
    }
}
