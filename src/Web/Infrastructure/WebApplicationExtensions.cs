using CuMusicClub.Web.Endpoints.v1.Auth;
using CuMusicClub.Web.Endpoints.v1.Avatars;
using CuMusicClub.Web.Endpoints.v1.Calendar;
using CuMusicClub.Web.Endpoints.v1.Data;
using CuMusicClub.Web.Endpoints.v1.Recap;
using CuMusicClub.Web.Endpoints.v1.Songs;
using CuMusicClub.Web.Endpoints.v1.Users;
using CuMusicClub.Web.Endpoints.v1.YandexLogin;

namespace CuMusicClub.Web.Infrastructure;

public static class WebApplicationExtensions
{
    public static WebApplication MapEndpoints(this WebApplication app)
    {
        var v1 = app.MapGroup("/api/v1");

        Auth.Map(v1
            .MapGroup("/auth")
            .WithTags("Auth"));

        Songs.Map(v1
            .MapGroup("/songs")
            .WithTags("Songs"));

        Data.Map(v1
            .MapGroup("/data")
            .WithTags("Data"));

        Users.Map(v1
            .MapGroup("/users")
            .WithTags("Users"));

        Avatars.Map(v1
            .MapGroup("/avatars")
            .WithTags("Avatars"));

        Calendar.Map(v1
            .MapGroup("/calendar")
            .WithTags("Calendar"));

        YandexLoginEndpoints.Map(v1.MapGroup("/yandex-login").WithTags("YandexLogin"));

        // Рекап года. Канонический путь — /api/v1/recap (как остальные эндпоинты мини-аппки);
        // короткий алиас /api/recap оставлен, потому что он зафиксирован в постановке задачи.
        Recap.Map(v1
            .MapGroup("/recap")
            .WithTags("Recap"));

        Recap.Map(app
            .MapGroup("/api/recap")
            .WithTags("Recap"));

        return app;
    }
}
