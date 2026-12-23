# syntax=docker/dockerfile:1.7

FROM node:22-alpine AS base
WORKDIR /app
RUN corepack enable pnpm

FROM base AS prod-deps
# Copy only frontend package files for cache efficiency
COPY src/Web/ClientApp/package.json src/Web/ClientApp/pnpm-lock.yaml ./
# Только прод-зависимости: dev-инструменты (vite, svelte-check, eslint) в рантайм не едут
RUN --mount=type=cache,id=pnpm-store,target=/pnpm/store \
	pnpm install --frozen-lockfile --prod

FROM base AS build-deps
# Copy only frontend package files for cache efficiency
COPY src/Web/ClientApp/package.json src/Web/ClientApp/pnpm-lock.yaml ./
# Use pnpm store cache mount for faster rebuilds
RUN --mount=type=cache,id=pnpm-store,target=/pnpm/store \
	pnpm install --frozen-lockfile

FROM build-deps AS builder
# Copy frontend source (this layer invalidates cache on source changes)
COPY src/Web/ClientApp/ ./
# Use pnpm store cache for build step
RUN --mount=type=cache,id=pnpm-store,target=/pnpm/store \
	pnpm run build

FROM node:22-alpine AS runtime
WORKDIR /app

# Set environment variables early
ENV HOST=0.0.0.0
ENV PORT=5173
ENV NODE_ENV=production

# Прод-зависимости и артефакты сборки. Статика из static/ уже лежит в build/client
# (её копирует vite), поэтому отдельного COPY static больше нет
COPY --from=prod-deps /app/node_modules ./node_modules
COPY --from=builder /app/build ./build
COPY src/Web/ClientApp/package.json ./

EXPOSE 5173

# Health check: node вместо wget — не тащим лишний пакет в образ
HEALTHCHECK --interval=10s --timeout=5s --start-period=10s --retries=3 \
    CMD node -e "fetch('http://127.0.0.1:'+(process.env.PORT||5173)+'/').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"

CMD ["node", "build/index.js"]
