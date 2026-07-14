# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY CSharp-Rewire.slnx Directory.Build.props global.json ./
COPY src/Rewire.Domain/Rewire.Domain.csproj src/Rewire.Domain/
COPY src/Rewire.Application/Rewire.Application.csproj src/Rewire.Application/
COPY src/Rewire.Infrastructure.Firestore/Rewire.Infrastructure.Firestore.csproj src/Rewire.Infrastructure.Firestore/
COPY src/Rewire.Infrastructure.Sqlite/Rewire.Infrastructure.Sqlite.csproj src/Rewire.Infrastructure.Sqlite/
COPY src/Rewire.Worker/Rewire.Worker.csproj src/Rewire.Worker/
RUN dotnet restore src/Rewire.Worker/Rewire.Worker.csproj

COPY src/ src/
RUN dotnet publish src/Rewire.Worker/Rewire.Worker.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN mkdir -p /var/lib/rewire && chown -R app:app /var/lib/rewire /app
USER app

ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    Worker__SqliteConnectionString="Data Source=/var/lib/rewire/rewire.db"

EXPOSE 8080
VOLUME ["/var/lib/rewire"]

COPY --from=build --chown=app:app /app/publish/ ./
ENTRYPOINT ["dotnet", "Rewire.Worker.dll"]
