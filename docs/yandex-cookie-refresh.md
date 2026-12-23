# Продление cookies Яндекс.Календаря без браузера

Дата исследования: 2026-12-23. Проверялось на живом аккаунте (прод `musicclub-prod`, cookies из
`data/yandex/cookie.txt` пода `musicclub-prod-backend`) и на публичной документации Яндекса.

## Итог

**Браузер для продления cookies не нужен.** Протухшая сессия восстанавливается одним GET-запросом к
`passport.yandex.ru/auth/update`: паспорт отдаёт полный новый набор cookies (`Session_id`, `sessionid2`,
`sessguard`, `yandex_login`, …), и календарный веб-API после этого отвечает `200` и работает как обычно.
Проверено на живом аккаунте, без логина и без капчи.

| # | Способ | Что даёт | Чего не даёт | Готовность в коде |
|---|--------|----------|--------------|-------------------|
| 1 | HTTP-продление через `passport.yandex.ru/auth/update` | полный набор cookies, все текущие функции (занятость людей, запись событий, почта) | не спасёт, когда умерла сама паспортная сессия (нужен логин) | нет, ~100 строк вместо Playwright |
| 2 | CalDAV + пароль приложения (`caldav.yandex.ru`) | свои и расшаренные календари, чтение/запись событий, вечный пароль | чужая занятость по email (`get-events-by-login`), почта | **уже реализовано** за флагом `YandexCalendar__Provider=CalDav` |
| 3 | OAuth device flow + API Календаря (`cloud-api.yandex.net`) | официальный REST, `refresh_token` продлевается бесконечно | требует регистрации OAuth-приложения и одноразового подтверждения человеком; чужая занятость — по правилам организации | нет |

Ключевой факт, ломающий текущую архитектуру: **Playwright не продлевает `Session_id`**. Заход Chromium на
`calendar.yandex.ru` не меняет значение `Session_id` (проверено: до/после планового прогона refresher'а хеш
`Session_id` и `sessionid2` идентичны, файл перезаписан, логин не потребовался). Браузер сейчас делает ровно
то же, что делает `curl` с тем же cookie-заголовком, — плюс, при протухании, умеет логиниться по паролю.
То есть 100% времени работы Playwright тратится впустую.

## Способ 1. HTTP-продление сессии (рекомендуется)

### Механика

Когда `Session_id` просрочен, Яндекс на любой странице отвечает `302` на

```
https://passport.yandex.ru/auth/update?retpath=<url-encoded целевой URL>
```

`/auth/update` — это паспортный «молчаливый апдейт»: если серверная сессия за `Session_id` ещё жива, паспорт
выдаёт **новый** `Session_id` (значение меняется) и полный комплект cookies, без пароля и без капчи. Если сессия
умерла — отдаётся страница логина и **никаких** session-cookies.

### Шаги

1. Прочитать cookies из файла (формат `a=1; b=2`), загрузить их в cookie-контейнер
   (`CookieContainer` / `curl -b`). Заголовок `Cookie:` руками на каждый хоп не годится: при редиректе
   на `passport.yandex.ru` клиент должен сам приложить cookies к следующему запросу — иначе цепочка
   обрывается на странице логина (проверено: `curl -H "Cookie: …" -L` не работает, `curl -b "…" -L` работает).
2. `GET https://passport.yandex.ru/auth/update?retpath=https%3A%2F%2Fcalendar.yandex.ru%2F`
   (работает и `retpath=https://360.yandex.ru/calendar/`, и protocol-relative `//calendar.yandex.ru/`).
   Обязательных заголовков нет: ни `User-Agent`, ни `_yasc`, ни `x-yandex-*` не нужны — проверено с
   дефолтным UA curl.
3. Забрать из ответа `Set-Cookie` в контейнер, сериализовать `name=value; …` в файл (атомарно, как сейчас).
4. Признак успеха: в ответе есть `Set-Cookie: Session_id=…`. Признак «сессия умерла»: `Session_id` не пришёл
   (паспорт отдаёт `200` со страницей логина, без редиректа и без ошибки — молчаливый отказ).
5. Дополнительно: `200` на `https://calendar.yandex.ru/` и наличие `"ckey":"…"` на странице календаря.

### Что проверено живьём (2026-12-23)

| Проверка | Результат |
|---|---|
| Валидные cookies → `GET calendar.yandex.ru` | `200`, `ckey` найден, `POST /api/models?_models=get-events` → `status: ok` |
| Валидные cookies → `get-events-by-login` (личное расписание) | `status: ok`, 2 события |
| Просроченный `Session_id` (сид из секрета, ~2,5 мес) → `/auth/update` | `302` → цель, выдан полный набор: `Session_id`, `sessionid2`, `sessguard`, `yandex_login`, `uniqueuid`, `sessar`, `pi`, `lah`, `mda2_beacon` |
| Восстановленные cookies → календарь | `200`; `ckey` получен; `get-events-by-login` → `status: ok` |
| Только `Session_id` (без `yandexuid`, `_yasc`, `i`, …) → `/auth/update` | полный набор выдан — `Session_id` самодостаточен |
| Только `yandexuid` / без cookies → `/auth/update` | session-cookies **не** выдаются |
| Поддельный `Session_id` → `/auth/update` | `200` (страница логина), `Session_id` не выдан |
| Новый `Session_id` после апдейта | отличается от прежнего (ротация есть) |
| `GET calendar.yandex.ru` с валидными cookies | `Session_id`/`sessionid2` **не** перевыпускаются, только `_yasc` |
| Прогон Playwright (перезапуск пода) | `Session_id` и `sessionid2` не изменились |

Отсюда: **продление делает только `/auth/update`**, обычные заходы на сервисы сессию не ротируют (значение
стабильно; продлевается ли срок жизни in-place — снаружи не наблюдается, см. «Не подтверждено»).

### Частота

`/auth/update` при живой сессии — безопасный no-op (отдаёт только `_yasc`), поэтому его можно дёргать
хоть каждый час. Разумно: раз в 6–24 часа, плюс немедленно при первой же ошибке авторизации в API.
Сколько живёт серверная паспортная сессия за `Session_id` и продлевает ли её сам вызов `/auth/update` —
**не подтверждено** (см. раздел проверок).

## Способ 2. CalDAV с паролем приложения (уже в коде)

- Сервер: `https://caldav.yandex.ru`, Basic auth: `<логин>@<домен>` + **пароль приложения** типа «Календарь».
- Principal: `/principals/users/<логин>@<домен>/` → `calendar-home-set` → список коллекций; `PROPFIND`,
  `REPORT` с `time-range`, `PUT` с `If-None-Match: *` / `If-Match: <ETag>`, `DELETE`.
- Видны календари из левой панели `calendar.yandex.ru`, включая расшаренные — после «Принять» приглашение и
  выдачи владельцем права «Редактирование содержимого календаря». Календарь из «Подписок» (по ics-адресу) —
  только чтение.
- Пароль приложения создаётся **только в браузере**: Яндекс ID → Безопасность → Пароли приложений → «Календарь».
  Программного API создания нет. Пароль показывается один раз, начинает работать **через 2–3 часа**, сбрасывается
  при «Выйти на всех устройствах» и при восстановлении доступа к аккаунту.
- В репозитории уже есть полный клиент (`src/Infrastructure/YandexCalDav/`), адаптер `CalDavOperationsAdapter` и
  ветка регистрации по `YandexCalendar__Provider=CalDav` (`YandexCalDav:BaseUrl/User/Password`).
- Ограничение, зашитое в код: `NullExternalScheduleProvider` — по CalDAV нельзя получить занятость **другого**
  человека по email. Это единственная функция, которую CalDAV не закрывает.

## Способ 3. OAuth device flow + API Календаря

Официальный REST: `https://cloud-api.yandex.net/v1/calendar/...` с заголовком `Authorization: OAuth <token>`.
Скоупы (регистрируются в OAuth-приложении): `calendar:read_all`, `calendar:write_all`, `calendar:events.read`,
`calendar:events.write`, `calendar:calendars.read`, `calendar:free_busy.read`, `calendar:resources.read`,
`calendar:my_settings.read/write`. Лимит — 5 запросов/с на пользователя (`429` при превышении).

Получение токена без браузера на сервере — device flow (документирован):

1. `POST https://oauth.yandex.ru/device/code`, form-urlencoded: `client_id`, `scope=calendar:events.read calendar:free_busy.read`,
   опционально `device_id`/`device_name`.
2. Ответ: `device_code`, `user_code`, `verification_url=https://oauth.yandex.ru/device`, `interval`, `expires_in=300`.
3. Человек один раз открывает `oauth.yandex.ru/device` на любом устройстве и вводит `user_code`.
4. Приложение опрашивает токен-эндпоинт с `device_code` (не чаще `interval`), получает `access_token` + `refresh_token`.
5. Дальше — `POST https://oauth.yandex.ru/token`, `grant_type=refresh_token&refresh_token=…` (+ `client_id`/`client_secret`
   или Basic-заголовок). Время жизни `refresh_token` равно времени жизни токена; документация рекомендует
   обновлять долгоживущие токены раз в 3 месяца. При обновлении сам `access_token` может не измениться.

Тип токена: «продлеваемый» (устаревает через несколько месяцев, продлевается при каждой авторизации; при
регистрации приложения показывается минимум, например «не менее 1 года») либо «ограниченный» (жёсткий срок).

Что нужно от владельца: зарегистрировать OAuth-приложение (веб-сервис, Redirect URI
`https://oauth.yandex.ru/verification_code`, нужные calendar-скоупы), один раз пройти device flow. Дальше сервер
живёт на `refresh_token` без человека.

Ограничения: cookies в `cloud-api` не работают (проверено: `401 UnauthorizedError` с валидными cookies) —
нужен именно OAuth-токен. `free-busy` отдаёт занятость по `user_email` и требует, чтобы запрашивающий был в той же
организации/федерации либо у пользователя была включена опция «Показывать мою занятость другим»; иначе `403`.
Для личного аккаунта, запрашивающего свою же занятость, доступ разрешён всегда.

## Что не работает и почему

| Вариант | Результат |
|---|---|
| `GET` любой страницы Яндекса (calendar, 360, mail, id.yandex.ru) «продлевает» `Session_id` | **Не подтверждено, скорее нет.** Ни один из ответов не содержит `Set-Cookie: Session_id`. Значение `Session_id` не меняется ни от захода Chromium, ни от вызовов веб-API |
| `passport.yandex.ru/passport?mode=sessioncheck|multisession|check|info`, `/am?mode=sessioncheck` | `200`, ставят только `lah` и `_yasc`; session-cookies не перевыпускают. Не использовать |
| `passport.yandex.ru/auth?retpath=…` | `200` (SPA-шелл паспорта), редиректа «уже залогинен» на сервере нет — проверка сессии на клиенте. Session-cookies не выдаёт |
| `POST /auth/update` с `Cookie:`-заголовком вместо cookie-контейнера | Цепочка редиректов рвётся: cookies не прикладываются к хопу на `passport.yandex.ru`, сессия не восстанавливается |
| Cookies в `cloud-api.yandex.net` | `401`, нужен OAuth |
| Создать пароль приложения программно | Нельзя: только UI Яндекс ID, показывается один раз, активируется 2–3 часа |
| Логин по паролю «как в браузере» по HTTP | Технически возможно (`passport.yandex.ru/am?app_platform=android` → `registration-validations/auth/multi_step/start` → `commit_password`), но: нужен `csrf_token`+`process_uuid` со страницы, `app_platform=android`, при подозрении — SmartCaptcha/`challenge` (SMS/phone_confirmation). Как автоматический путь ненадёжно |
| Playwright «продлевает сессию» | Не продлевает: значение `Session_id` не меняется. Полезен только как средство логина при мёртвой сессии |

## Логин без браузера: что реально есть в 2026

- **Device flow / код на странице** (`oauth.yandex.ru/device/code` → `user_code` → `oauth.yandex.ru/device`) —
  документированный, человек участвует один раз, сервер браузера не запускает. Лучший вариант «первичного входа».
- **QR-логин** мобильного паспорта (`/pwl-yandex`: CSRF → создание сессии → поллинг → `x_token`) — реализован в
  открытой библиотеке `trudenboy/ya-passport-auth` (MIT, 2026). Требует сканирования QR телефоном с Яндекс-приложением.
- **Обмен cookies → OAuth-токен**: `POST https://mobileproxy.passport.yandex.net/1/bundle/oauth/token_by_sessionid`
  с `client_id`/`client_secret` мобильного клиента и заголовками `ya-client-host`, `ya-client-cookie`. Даёт токен
  мобильного клиента (не calendar-скоупы), поэтому для календаря не годится, но подтверждает: паспорт умеет
  выдавать токены по cookies.
- **Пароль по HTTP** — см. таблицу выше: работает в лабораторных условиях, ломается на капче/2FA.

## Альтернативы без cookies

- **Приватный ICS зала** (`/export/ics.xml?private_token=…`) — уже используется и **полностью покрывает занятость
  зала**: проверено живьём 2026-12-23, `200`, 337 `VEVENT`, 7 `RRULE`, 334 `ATTENDEE`, `ORGANIZER` на месте.
  Токен не протухает. Это лучший источник именно для «занятости зала», и он уже не зависит от cookies.
- **Публикация календаря / embed** — требует действий владельца календаря в UI; даёт только чтение и тот же набор
  событий, что ICS. Преимуществ перед `private_token` нет.
- **CalDAV** — см. способ 2: покрывает чтение/запись своих и расшаренных календарей, но не чужую занятость.
- **API Календаря (OAuth)** — покрывает и события, и `free-busy`, и запись; единственный официальный путь.

Чего ICS не даёт и что действительно требует cookies/OAuth: `get-events-by-login` (личное расписание и занятость
конкретного человека), `create-event`/`delete-event` в слое бота и почтовый поиск контактов (`ckey` почты).

## Риски

- **Срок жизни `Session_id`.** Точная величина не измерена. Эмпирика: сессия, полученная в начале октября 2026,
  к 23 декабря уже отдавала `302` на паспорт, но `/auth/update` её восстановил. Отсюда рабочая гипотеза: цепочка
  живёт, пока жива серверная паспортная сессия; `Session_id` можно обновлять бесконечно, пока не сработает
  инвалидация. Гипотезу нужно подтвердить наблюдением (шаги ниже).
- **Инвалидация.** Смена пароля, «Выйти на всех устройствах», восстановление доступа, блокировка — рвут цепочку
  без возможности восстановления по HTTP. Тогда нужен либо новый логин (device flow/QR), либо пароль приложения.
- **Привязка к IP/устройству.** Жёсткой привязки не обнаружено: один и тот же набор cookies успешно работал с двух
  разных внешних IP (прод-под и рабочая машина) и с другим `User-Agent`, без капчи. Но антибот-кука `_yasc`
  существует, и при «подозрительной» активности возможны проверки — не подтверждено, насколько агрессивно.
- **Недокументированность `/auth/update`.** Это внутренний эндпоинт паспорта: может измениться без предупреждения.
  Нужен фолбэк (Playwright или ручной вход) и явный лог, когда восстановление не удалось.
- **ToS.** Автоматизация веб-интерфейса и внутреннего API (`/api/models`) не описана в пользовательском соглашении;
  риск — блокировка аккаунта при агрессивном поведении. Держать частоту низкой (единицы запросов в час), не
  распараллеливать, не ретраить в цикле.
- **Почта.** `ckey` почты сейчас получается с ошибкой: `https://mail.yandex.ru/?uid=…` отдаёт `301`, регулярка
  `"ckey":"…"` не находит значения → `YandexWebAuthException` → `YandexWebSession.RefreshAsync` → **лишний запуск
  Playwright**. То есть часть «браузерных» прогонов вызвана не протуханием сессии, а сломанным путём почты.

## Минимальная правка в бэкенде

Менять только `src/Infrastructure/Yandex/YandexCookieRefresher.cs` (интерфейс `IYandexCookieRefresher` не трогать):

1. В `RefreshCookiesAsync` вместо запуска Playwright:
   - прочитать cookie-файл, загрузить в `CookieContainer` (`HttpClientHandler { UseCookies = true, CookieContainer = c, AllowAutoRedirect = true }`);
   - `GET https://passport.yandex.ru/auth/update?retpath=https%3A%2F%2Fcalendar.yandex.ru%2F`;
   - если в контейнере появился/обновился `Session_id` — сериализовать все `yandex*`-cookies в файл (атомарно, как сейчас) и вернуть `true`;
   - проверить результат `GET https://calendar.yandex.ru/` (`200` и `ckey` в HTML) — это и есть приёмка.
2. Фолбэк оставить: если `/auth/update` не дал `Session_id` — вызвать прежний путь Playwright (он теперь нужен
   только для логина, а не для «продления»). Ввести опцию `YandexCalendar__RefreshMode` = `Http` (по умолчанию) |
   `HttpWithBrowserFallback` | `Browser`.
3. `YandexCookieRefreshHostedService` не меняется: интервал 6 ч остаётся, вызов идёт через тот же интерфейс.
   Имеет смысл уменьшить интервал до 1–3 ч — HTTP-запрос дешёвый и безопасный.
4. Отдельным маленьким фиксом: в `YandexWebSession.FetchCKeyAsync` для почты использовать актуальный URL
   (mail редиректит `301`; нужно либо `AllowAutoRedirect=false` + разбор `Location`, либо страница 360-почты),
   иначе каждая неудачная попытка тянет за собой запуск браузера.
5. Альтернатива «совсем без cookies» — переключить `YandexCalendar__Provider=CalDav` и завести пароль приложения
   (`YandexCalDav:User/Password`); тогда теряется личная занятость (`NullExternalScheduleProvider`) и почта.

Если нужен полностью официальный путь — способ 3 (device flow + `refresh_token`), но это новый клиент
(`cloud-api.yandex.net`) и регистрация OAuth-приложения, то есть не «минимальная правка».

## Браузер в образе

Раз продление идёт по HTTP, Chromium из прод-образа убран: `docker/backend/Dockerfile` по умолчанию собирается
без него (`WITH_BROWSER=false`), а Playwright-путь при отсутствии браузера пишет предупреждение и отказывается
работать. Когда нужен вход по логину/паролю — образ собирается одной командой с `--build-arg WITH_BROWSER=true`
(см. README, раздел «Docker-образы»).

## Почта: почему `abook-contacts` не работает (проверено 2026-12-23, живой прод-аккаунт)

Подсказки логинов по e-mail (`YandexEmailSearchService` → модель `abook-contacts` в
`mail.yandex.ru/web-api/models/liza1`) не зависят ни от ckey, ни от браузера:

- `https://mail.yandex.ru/?uid=<uid>` с cookies из файла уводит на `360.yandex.ru/mail/` (2 хопа) и отдаёт `ckey`
  (68 символов — как у календаря), то есть ckey добывается по HTTP;
- `POST .../liza1?_m=abook-contacts` с этим ckey, с ckey календаря и **вообще без** `_ckey` даёт один и тот же ответ
  `{"models":[{"status":"error","error":{"code":"AUTH_NO_AUTH"}}]}` (тело 256 байт);
- свежий cookie-jar после загрузки страницы почты (26 cookies вместо 22) результата не меняет;
- календарь с теми же cookies работает: `get-events` → `status: ok`.

Вывод: `liza1` (старый web-API почты) не авторизует эту сессию вообще — ни HTTP-ckey, ни браузерный профиль
(Playwright на почту никогда не заходил, и `YandexMailClient` всегда ходил по HTTP с теми же cookies). Это не
регрессия HTTP-продления: деградируют только подсказки логинов по адресной книге почты (email-backfill),
календарь и занятость не затронуты. В бэкенде на такой отказ — одна строка Warning и часовой предохранитель
(`YandexMailApiCircuit`), иначе повтор идёт на каждого пользователя (в проде — цикл раз в ~2 секунды).

## Что нужно проверить на живом аккаунте (только шаги)

1. **Срок жизни цепочки.** Раз в сутки вызывать `/auth/update` с текущими cookies и писать в лог: был ли выдан
   новый `Session_id`, длина, ответ календаря. Через 1–2 месяца видно, продлевается ли сессия бесконечно.
2. **Реакция на паузу.** Отдельно проверить набор cookies, который не трогали 2–4 недели: восстановится ли
   `/auth/update` (это и есть ответ на «как часто надо дёргать»).
3. **Мёртвая сессия.** Взять заведомо просроченный набор (сид из секрета) и убедиться, что после «Выйти на всех
   устройствах» `/auth/update` перестаёт выдавать `Session_id` — зафиксировать поведение для алерта.
4. **Другой IP/UA.** Прогнать `/auth/update` с прод-пода и снаружи (уже частично сделано: оба работают), затем с
   «чужого» зарубежного IP — есть ли капча.
5. **CalDAV.** Создать пароль приложения типа «Календарь», дождаться 2–3 часов, `PROPFIND /principals/users/<логин>@<домен>/`,
   проверить, что в списке есть слой бота (`LayerId=36383467`) и календарь зала; `REPORT` с `time-range` за неделю.
6. **OAuth.** Зарегистрировать приложение со скоупами `calendar:events.read calendar:free_busy.read`, пройти
   device flow, проверить `POST /v1/calendar/free-busy/users/search` для своего email и для чужого (ожидаемо `403`),
   затем `grant_type=refresh_token` через 3 месяца.
7. **Почта.** Проверено (см. «Почта: почему `abook-contacts` не работает»): `mail.yandex.ru` уводит на 360-почту и
   ckey отдаёт, но `liza1`/`abook-contacts` отвечает `AUTH_NO_AUTH` при любой ckey.

## Не подтверждено

- Продлевает ли `/auth/update` (или любая активность) **срок жизни** серверной сессии, или только перевыпускает
  cookie. Снаружи не наблюдаемо: `Set-Cookie` с `Expires` для `Session_id` не приходит, в профиле Chromium
  `Session_id`/`sessionid2` не персистятся (в `Cookies`-БД их нет — они session-scoped).
- Точный TTL `Session_id`, `sessionid2`, `sessguard`.
- Требуется ли подписка Яндекс 360 для API Календаря на личном аккаунте: в документации требования подписки нет,
  но и явного «доступно всем» тоже; проверять на живом аккаунте.
- Точные правила антибота для `/auth/update` при частых вызовах.

## Источники

- Доступ к API Календаря Яндекс 360 (скоупы, `cloud-api.yandex.net`): <https://yandex.ru/dev/yandex-360/calendar/ru/access>
- Занятость пользователей (`free-busy`, правила доступа): <https://yandex.ru/dev/yandex-360/calendar/ru/api/free-busy/search-users>
- О сервисе (лимит 5 rps): <https://yandex.ru/dev/yandex-360/calendar/ru/index>
- OAuth в Яндексе, время жизни токена: <https://yandex.ru/dev/id/doc/ru/concepts/ya-oauth-intro>
- Обновление токена по `refresh_token`: <https://yandex.ru/dev/id/doc/ru/tokens/refresh-client>
- Ввод кода на странице авторизации (device flow: `/device/code`, `oauth.yandex.ru/device`): <https://yandex.ru/dev/id/doc/ru/codes/screen-code-oauth>
- Пароли приложений Яндекс ID (CalDAV, создание только в UI, активация 2–3 ч, сброс): <https://yandex.ru/support/id/ru/authorization/app-passwords>
- Яндекс закрыл вход по основному паролю в CalDAV/IMAP/WebDAV (с 05.2023): <https://lifehacker.ru/yandeks-otklyuchaet-vxod-po-parolyu>
- Синхронизация календаря на компьютере (пароль приложения + CalDAV): <https://yandex.ru/support/yandex-360/customers/calendar/web/ru/data-exchange/synchronization/sync-desktop>
- CalDAV Яндекса: principal, `calendar-home-set`, `REPORT`, `PUT`/`ETag`: <https://buildbook.org/integrations/yandex-calendar>
- Видимость расшаренных календарей и права «Редактирование содержимого календаря»: <https://samreshuuu.ru/integrations/yandex-calendar.md>
- Открытая библиотека паспорта (QR, device flow, `refresh_passport_cookies`, `login_cookies`): <https://github.com/trudenboy/ya-passport-auth>
- Паспортный флоу логина по паролю (`multi_step/start`, `commit_password`, challenge) и `token_by_sessionid`: <https://github.com/MarshalX/yandex-music-api/issues/601>
- Cookie Policy Яндекса (`session_id` как техническая cookie): <https://yandex.com/legal/cookies_policy_eng/en>

## Приложение: журнал экспериментов (2026-12-23, прод-аккаунт)

Все запросы — обычный `curl` без Playwright; cookies брались из `data/yandex/cookie.txt` пода
`musicclub-prod-backend`, значения не выводились.

1. `GET calendar.yandex.ru` с cookies из файла → `200`, `Set-Cookie` только `isSmartAuth360`, `_yasc`.
2. `GET 360.yandex.ru/calendar/`, `passport.yandex.ru/`, `mail.yandex.ru/` → `200`/`301`, session-cookies не
   перевыпускаются.
3. `GET passport.yandex.ru/?mode=sessioncheck|multisession|check|info`, `/am?mode=sessioncheck` → `200`, только `lah`+`_yasc`.
4. `POST /api/models?_models=get-events` (layer 36383467) → `200`, `status: ok`.
5. `POST /api/models?_models=get-events-by-login` → `status: ok`, 2 события (нужен `login` без домена; с `email`
   в чужом домене модель отвечает ошибкой).
6. `cloud-api.yandex.net/v1/calendar/events` с cookies → `401 UnauthorizedError`; `free-busy/users/search` → `401`.
7. Перезапуск пода → refresher отработал (`37 cookies`, логин тот же), файл перезаписан, `Session_id`/`sessionid2`
   **идентичны** (хеши совпали) — браузер ничего не продлевает.
8. Сид из секрета (`YandexCalendar__Cookie`, `Session_id` просрочен) → `302 passport.yandex.ru/auth/update?retpath=…`.
9. `GET /auth/update?retpath=https://360.yandex.ru/calendar/` с этим сидом и cookie-контейнером → `200`, выдан
   полный набор cookies с новым `Session_id`; `GET calendar.yandex.ru` → `200`; `ckey` получен;
   `get-events-by-login` → `status: ok`.
10. То же с `retpath=//calendar.yandex.ru/` и `retpath=https://calendar.yandex.ru/` → одинаковый результат.
11. Только `Session_id` → набор выдан; только `yandexuid` или без cookies → не выдан; поддельный `Session_id` →
    `200` без `Session_id`.
12. `curl -H "Cookie: …" -L` на `calendar.yandex.ru` → застревает на `/auth/update` без сессии;
    `curl -b "…" -L` → доходит до календаря и получает `Session_id`. Вывод: нужен cookie-контейнер, а не заголовок.
13. `export/ics.xml?private_token=…` → `200`, 232 КБ, 337 `VEVENT`, 334 `ATTENDEE`, `ORGANIZER` есть.
14. Логи пода: `YandexMailClient` падает на `mail.yandex.ru` (`301`, `ckey` не найден) → лишний `RefreshAsync` (Playwright).
