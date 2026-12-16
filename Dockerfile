# syntax=docker/dockerfile:1
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY Directory.Build.props AiItDepartment.sln .editorconfig ./
COPY src/AiItDepartment.Core/AiItDepartment.Core.csproj src/AiItDepartment.Core/
COPY src/AiItDepartment.Api/AiItDepartment.Api.csproj src/AiItDepartment.Api/
RUN dotnet restore src/AiItDepartment.Api/AiItDepartment.Api.csproj
COPY src/ src/
RUN dotnet publish src/AiItDepartment.Api/AiItDepartment.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app
# Unprivileged containers can't open raw ICMP sockets, so .NET's Ping falls back to the system ping binary.
RUN apt-get update \
    && apt-get install -y --no-install-recommends iputils-ping \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /app .
# The database and encryption keys live here; mount a volume so they survive upgrades.
RUN mkdir -p /app/data && chown "$APP_UID" /app/data
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DataDirectory=/app/data
VOLUME ["/app/data"]
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "AiItDepartment.Api.dll"]
