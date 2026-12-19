# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props .editorconfig ./
COPY src/Linkly.Core/Linkly.Core.csproj src/Linkly.Core/
COPY src/Linkly.Infrastructure/Linkly.Infrastructure.csproj src/Linkly.Infrastructure/
COPY src/Linkly.Api/Linkly.Api.csproj src/Linkly.Api/
RUN dotnet restore src/Linkly.Api/Linkly.Api.csproj
COPY src/ src/
RUN dotnet publish src/Linkly.Api/Linkly.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8201 \
    ASPNETCORE_ENVIRONMENT=Production
COPY --from=build /app/publish .
USER app
EXPOSE 8201
ENTRYPOINT ["dotnet", "Linkly.Api.dll"]
