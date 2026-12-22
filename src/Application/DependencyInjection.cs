using System.Reflection;
using CuMusicClub.Application.Services.Auth;
using CuMusicClub.Application.Services.Calendar;
using CuMusicClub.Application.Services.DataEntry;
using CuMusicClub.Application.Services.Images;
using CuMusicClub.Application.Services.Permission;
using CuMusicClub.Application.Services.Recap;
using CuMusicClub.Application.Services.Recap.Rehearsals;
using CuMusicClub.Application.Services.Roadie;
using CuMusicClub.Application.Services.Song;
using CuMusicClub.Application.Services.Telegram;
using CuMusicClub.Application.Services.User;
using FluentValidation;
using Microsoft.Extensions.Hosting;

namespace Microsoft.Extensions.DependencyInjection;

public static class DependencyInjection
{
    public static void AddApplicationServices(this IHostApplicationBuilder builder)
    {
        builder.Services.AddValidatorsFromAssembly(Assembly.GetExecutingAssembly());

        builder.Services.AddScoped<ISongService, SongService>();
        builder.Services.AddScoped<ITelegramAuthService, TelegramAuthService>();
        builder.Services.AddScoped<ITelegramChatService, TelegramChatService>();
        builder.Services.AddScoped<IPermissionService, PermissionService>();
        builder.Services.AddScoped<IAuthService, AuthService>();
        builder.Services.AddMemoryCache();
        builder.Services.AddScoped<IExternalLoginService, ExternalLoginService>();
        builder.Services.AddScoped<IDataEntryService, DataEntryService>();
        // Singleton: кэш превью живёт всё время жизни приложения
        builder.Services.AddSingleton<IImageResizeService, ImageResizeService>();
        builder.Services.AddScoped<IRoadieService, RoadieService>();
        builder.Services.AddScoped<ICalendarService, CalendarService>();
        builder.Services.AddScoped<ICalendarSyncService, CalendarSyncService>();
        builder.Services.AddScoped<ITimetableService, TimetableService>();
        builder.Services.AddScoped<IDayScheduleService, DayScheduleService>();
        builder.Services.AddScoped<IRehearsalBookingService, RehearsalBookingService>();
        builder.Services.AddScoped<IWeeklyDigestService, WeeklyDigestService>();
        builder.Services.AddScoped<IRehearsalReportService, RehearsalReportService>();
        builder.Services.AddScoped<IRecapService, RecapService>();
        builder.Services.AddScoped<IRehearsalSyncService, RehearsalSyncService>();
        builder.Services.AddScoped<IIcsFeedGenerator, IcsFeedGenerator>();
        builder.Services.AddScoped<IYandexLoginService, YandexLoginService>();
        builder.Services.AddScoped<IYandexEmailBackfillService, YandexEmailBackfillService>();
    }
}