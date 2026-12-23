namespace CuMusicClub.Web.Endpoints.v1.Avatars;

public static partial class Avatars
{
    public static void Map(RouteGroupBuilder group)
    {
        group.RequireAuthorization();

        group.MapGet("/{userId:guid}", Get);
    }
}
