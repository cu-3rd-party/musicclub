# syntax=docker/dockerfile:1.7

# Chromium нужен только опциональному браузерному входу в Яндекс (Playwright-фолбэк: логин/пароль,
# когда паспортная сессия умерла). Продление cookies идёт по HTTP (passport /auth/update), поэтому
# по умолчанию образ собирается БЕЗ браузера:
#   docker build -f docker/backend/Dockerfile .                                # без Chromium
#   docker build -f docker/backend/Dockerfile --build-arg WITH_BROWSER=true .   # с Chromium
ARG WITH_BROWSER=false

# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Install system dependencies and tools early (cached until apt-cache updates)
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        wget \
        libkrb5-3 \
        libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

# Layer 1: Copy only props and project files (minimal cache invalidation)
COPY Directory.Build.props Directory.Packages.props *.slnx ./
COPY src/Application/Application.csproj src/Application/
COPY src/Domain/Domain.csproj src/Domain/
COPY src/Infrastructure/Infrastructure.csproj src/Infrastructure/
COPY src/Shared/Shared.csproj src/Shared/
COPY src/Web/Web.csproj src/Web/

# Layer 2: Restore dependencies (cached unless .csproj or .props files change)
# Use cache mount for NuGet packages to speed up subsequent builds
RUN --mount=type=cache,id=nuget-build,target=/root/.nuget/packages \
    dotnet restore src/Web/Web.csproj

# Layer 3: Copy source code (invalidates cache only when source changes)
COPY src/ src/

# Layer 4: Build and publish
# OpenApiGenerateDocuments=false: document generation runs the whole app (including DB init),
# which must not happen during an image build; docs are served live via MapOpenApi at runtime
# --runtime linux-x64: без RID publish кладёт native-ассеты всех платформ (win/osx/arm/musl) —
# ~460 МБ вместо ~12 МБ (SkiaSharp, SQLite, шрифты и прочее)
WORKDIR /src/src/Web
RUN --mount=type=cache,id=nuget-build,target=/root/.nuget/packages \
    dotnet publish Web.csproj -c Release -o /app/publish \
        --runtime linux-x64 --self-contained false \
        /p:UseAppHost=false /p:PublishRunWebpack=false /p:OpenApiGenerateDocuments=false

# Драйвер Playwright (node + cli.js, ~130 МБ) публикуется всегда, но в рантайм попадает только
# в браузерной сборке: уносим его из /app/publish, чтобы COPY приложения не тащил драйвер за собой
RUN mv /app/publish/.playwright /app/playwright-driver

# --- Переключатель браузера ----------------------------------------------------------------
# Chromium для браузерной сборки: скачиваем в build-стадии и оставляем рядом с драйвером.
# Имена стадий browser-true / browser-false — чтобы их выбирал WITH_BROWSER как есть.
FROM build AS browser-true
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright
RUN /app/playwright-driver/node/linux-x64/node /app/playwright-driver/package/cli.js install chromium \
    && mv /app/playwright-driver /app/browser

# Заглушка для обычной сборки: пустые каталоги вместо драйвера и Chromium
FROM build AS browser-false
RUN mkdir -p /app/browser /ms-playwright

# Какой из двух вариантов попадёт в рантайм — решает WITH_BROWSER
FROM browser-${WITH_BROWSER} AS browser

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ARG WITH_BROWSER

# Set environment variables before copying (so they're cached)
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
ENV PLAYWRIGHT_BROWSERS_PATH=/ms-playwright

# Базовые зависимости: wget — healthcheck, krb5 — Npgsql (GSSAPI)
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        wget \
        libkrb5-3 \
        libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

# Драйвер Playwright (в обычной сборке — пустой каталог) и бинарники Chromium.
# Копируются отдельным слоем до кода, чтобы установка системных библиотек Chromium
# не пересобиралась на каждый коммит приложения
COPY --from=browser /app/browser ./.playwright
COPY --from=browser /ms-playwright /ms-playwright

# Системные библиотеки Chromium (libglib, libnss, ...) — только в браузерной сборке
RUN if [ "$WITH_BROWSER" = "true" ]; then \
        ./.playwright/node/linux-x64/node ./.playwright/package/cli.js install-deps chromium; \
    fi \
    && rm -rf /var/lib/apt/lists/*

# Copy published application
COPY --from=build /app/publish .

# Prepare directories for Yandex browser data (mounted as volume)
RUN mkdir -p /app/data/yandex

# Expose the port the app runs on
EXPOSE 8080
# Prometheus /metrics
EXPOSE 8082

# Health check endpoint
HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
    CMD wget --no-verbose --tries=1 --spider http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["dotnet", "CuMusicClub.Web.dll"]
