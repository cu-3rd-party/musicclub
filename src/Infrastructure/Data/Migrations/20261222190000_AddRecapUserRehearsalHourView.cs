using CuMusicClub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CuMusicClub.Infrastructure.Data.Migrations
{
    /// <summary>
    /// Вьюха часов репетиций участника (<c>recap_user_rehearsal_hour</c>) — гистограмма
    /// «когда я чаще всего репетировал» в личном рекапе. Отдельной миграцией, потому что
    /// <see cref="RecapViews.RehearsalStatements"/> уже применён выпущенной <c>AddRecapRehearsalViews</c>.
    /// </summary>
    [Migration("20261222190000_AddRecapUserRehearsalHourView")]
    public partial class AddRecapUserRehearsalHourView : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var statement in RecapViews.HourStatements)
                migrationBuilder.Sql(statement);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP VIEW IF EXISTS recap_user_rehearsal_hour;");
        }
    }
}
