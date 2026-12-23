# ERP система для музклуба ЦУ

крутое место бтв https://data.metabrainz.org/pub/musicbrainz/data/fullexport/20260806-144707/

### текущая схема бд
все что связано с календарями и ивентами пока что Work In Progress
![схема бд](docs/musicclub_v2.png)

### Docker-образы

```bash
docker build -f docker/backend/Dockerfile .      # бэкенд, ~110 МБ (сжатый)
docker build -f docker/frontend/Dockerfile .     # фронтенд, ~80 МБ (сжатый)
```

Chromium в образ не входит: cookies Яндекс.Календаря продлеваются по HTTP (паспорт `/auth/update`), а браузер
нужен только для входа по логину/паролю, когда паспортная сессия умерла. Без браузера приложение стартует
штатно и пишет в лог предупреждение, если браузерный вход всё-таки понадобился. Собрать образ с браузером:

```bash
docker build -f docker/backend/Dockerfile --build-arg WITH_BROWSER=true -t musicclub-backend-browser .
```

С `WITH_BROWSER=true` в образ попадают бинарники Chromium (~900 МБ) и его системные библиотеки — такой образ
имеет смысл держать только для ручного входа в Яндекс, не для постоянной работы.
