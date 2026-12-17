# Build the web app
FROM node:22-alpine AS web
WORKDIR /src/web
COPY web/package.json web/package-lock.json ./
RUN npm ci
COPY web/ ./
RUN npx tsc -b && npx vite build --outDir /out/wwwroot

# Build and test the API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY WorkshopDesk.slnx ./
COPY src/ src/
COPY tests/ tests/
RUN dotnet restore src/Velkora.Workshop.Api/Velkora.Workshop.Api.csproj
RUN dotnet publish src/Velkora.Workshop.Api/Velkora.Workshop.Api.csproj -c Release -o /out/app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /out/app ./
COPY --from=web /out/wwwroot ./wwwroot
COPY deploy/start.sh /app/start.sh
# Uploaded files live under Files__Root. Mount a disk or volume there, or they are lost when the container is replaced.
# start.sh runs as root only long enough to make that folder writable, then runs the app as the non-root app user.
RUN chmod 755 /app/start.sh && mkdir -p /app/data/files && chown -R $APP_UID:$APP_UID /app/data
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    Files__Root=/app/data/files
EXPOSE 8080
ENTRYPOINT ["/app/start.sh"]
