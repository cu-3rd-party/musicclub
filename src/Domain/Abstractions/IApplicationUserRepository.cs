using CuMusicClub.Domain.Entities;

namespace CuMusicClub.Domain.Abstractions;

/// <summary>
/// Фильтр приватности при подборе людей: <see cref="Any"/> — без фильтра,
/// <see cref="AllowAdding"/> — только те, кому можно добавлять участия,
/// <see cref="AllowRemoving"/> — только те, кого можно снимать с участий.
/// </summary>
public enum UserPrivacyFilter
{
    Any = 0,
    AllowAdding = 1,
    AllowRemoving = 2,
}

/// <summary>
/// Запрос страницы людей для пикеров (назначение на роль, снятие с роли).
/// Пагинация, поиск и фильтры выполняются в SQL; <see cref="ExactRoleTitles"/> и
/// <see cref="RelatedRoleTitles"/> задают сортировку по релевантности роли —
/// точные совпадения названия весят больше похожих.
/// </summary>
/// <param name="Search">Поиск по отображаемому имени, имени/фамилии и username.</param>
/// <param name="Skip">Сколько строк пропустить.</param>
/// <param name="Take">Сколько строк вернуть.</param>
/// <param name="IncludeUserIds">Если задано — ограничить выборку этими людьми.</param>
/// <param name="ExcludeUserIds">Исключить этих людей (участники песни, сам пользователь).</param>
/// <param name="Privacy">Фильтр по настройкам приватности.</param>
/// <param name="ExactRoleTitles">Названия ролей, совпадающих с целевой ролью (вес 2).</param>
/// <param name="RelatedRoleTitles">Названия похожих ролей (вес 1).</param>
/// <param name="PinFirstUserId">Кого поднять в начало списка (обычно сам пользователь).</param>
public sealed record UserDirectoryQuery(
    string? Search,
    int Skip,
    int Take,
    IReadOnlyCollection<Guid> IncludeUserIds,
    IReadOnlyCollection<Guid> ExcludeUserIds,
    UserPrivacyFilter Privacy,
    IReadOnlyCollection<string> ExactRoleTitles,
    IReadOnlyCollection<string> RelatedRoleTitles,
    Guid? PinFirstUserId);

/// <summary>Страница людей: сами люди и общее количество подходящих под фильтр.</summary>
public sealed record UserDirectoryPage(IReadOnlyList<ApplicationUser> Users, int TotalCount);

/// <summary>Репозиторий пользователей приложения.</summary>
public interface IApplicationUserRepository : IRepository<ApplicationUser>
{
    Task<ApplicationUser?> FindByTgUserIdAsync(long tgUserId, CancellationToken cancellationToken = default);

    /// <summary>Пользователи, у которых ещё нет ни одного права (для бэкфилла прав).</summary>
    Task<IReadOnlyList<ApplicationUser>> GetUsersWithoutPermissionsAsync(int limit,
        CancellationToken cancellationToken = default);

    /// <summary>Все права пользователя (строковые значения из таблицы <c>user_permissions</c>).</summary>
    Task<IReadOnlyList<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Добавляет права пользователю (идемпотентно — уже существующие не трогает).
    /// Не сохраняет изменения; вызов <see cref="IRepository{TEntity}.SaveChangesAsync"/> — обязанность вызывающего.
    /// </summary>
    Task GrantPermissionsAsync(Guid userId,
        IEnumerable<string> permissions,
        CancellationToken cancellationToken = default);

    /// <summary>Все пользователи (с настройками приватности), опционально с фильтром по имени/username.</summary>
    Task<IReadOnlyList<ApplicationUser>> GetUsersAsync(string? query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Страница людей для пикеров: поиск, фильтры, пагинация и сортировка по релевантности роли
    /// считаются в SQL (без выгрузки всей таблицы в память).
    /// </summary>
    Task<UserDirectoryPage> GetUsersPageAsync(UserDirectoryQuery query,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Все известные названия ролей: базовые из <c>role_title</c> и свободный текст из <c>song_role</c>.
    /// Нужны, чтобы сопоставить целевую роль с тем, как роли записаны у людей.
    /// </summary>
    Task<IReadOnlyList<string>> GetKnownRoleTitlesAsync(CancellationToken cancellationToken = default);

    /// <summary>Пользователи, у которых в <c>user_permissions</c> есть ровно это право.</summary>
    Task<IReadOnlyList<ApplicationUser>> GetUsersByPermissionAsync(string permission,
        CancellationToken cancellationToken = default);

    /// <summary>Настройки приватности пользователя (null — настроек нет, трактуется как «разрешено»).</summary>
    Task<UserPreferences?> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Сохраняет настройки приватности пользователя (upsert: создаёт строку при отсутствии).
    /// Не сохраняет изменения; вызов <see cref="IRepository{TEntity}.SaveChangesAsync"/> — обязанность вызывающего.
    /// </summary>
    Task SetPreferencesAsync(Guid userId,
        bool allowAdding,
        bool allowRemoving,
        CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Найти пользователя по YandexLogin.
    /// </summary>
    Task<ApplicationUser?> FindByYandexLoginAsync(string yandexLogin, CancellationToken cancellationToken = default);
}
