using CuMusicClub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CuMusicClub.Infrastructure.Data.Migrations
{
    /// <summary>
    /// Вьюхи рекапа года (<c>recap_*</c>) и функция нормализации ролей.
    /// DDL лежит в <see cref="RecapViews"/> — тот же SQL применяет инициализатор БД,
    /// потому что в Development схема создаётся EnsureCreated-ом и миграции не применяются.
    /// </summary>
    [Migration("20261222120000_AddRecapViews")]
    public partial class AddRecapViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var statement in RecapViews.Statements)
                migrationBuilder.Sql(statement);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_booking;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_roadie;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_lineups;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_copilots;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_user_songs;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_user_roles;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_user_role_stats;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_role_stats;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_artist_year;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_song_year;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS recap_normalize_role(text);");
        }
    }
}
