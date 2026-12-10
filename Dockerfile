FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore first, from the files that decide it, so the layer is cached until a package changes.
COPY global.json nuget.config Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/RateLimiter.Api/RateLimiter.Api.csproj src/RateLimiter.Api/
RUN dotnet restore src/RateLimiter.Api/RateLimiter.Api.csproj
COPY src/ src/
RUN dotnet publish src/RateLimiter.Api/RateLimiter.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "RateLimiter.Api.dll"]
