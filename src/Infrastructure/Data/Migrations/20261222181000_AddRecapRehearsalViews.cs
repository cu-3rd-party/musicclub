using CuMusicClub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CuMusicClub.Infrastructure.Data.Migrations
{
    /// <summary>
    /// Вьюхи статистики репетиций (<c>recap_rehearsal_*</c>). Идут отдельной миграцией:
    /// им нужна таблица <c>rehearsal_event</c>, поэтому в первую волну <see cref="RecapViews.Statements"/> не входят.
    /// </summary>
    [Migration("20261222181000_AddRecapRehearsalViews")]
    public partial class AddRecapRehearsalViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var statement in RecapViews.RehearsalStatements)
                migrationBuilder.Sql(statement);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_user_rehearsal;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_rehearsal_time;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_rehearsal_song;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_rehearsal_month;");
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_rehearsal_year;");
        }
    }
}
