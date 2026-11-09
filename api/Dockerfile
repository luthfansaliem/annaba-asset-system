# syntax=docker/dockerfile:1
# Build context: ./api   →   docker build -t annaba-asset-api ./api
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY AnnabaAsset.sln ./
COPY src/AnnabaAsset.Domain/AnnabaAsset.Domain.csproj src/AnnabaAsset.Domain/
COPY src/AnnabaAsset.Application/AnnabaAsset.Application.csproj src/AnnabaAsset.Application/
COPY src/AnnabaAsset.Infrastructure/AnnabaAsset.Infrastructure.csproj src/AnnabaAsset.Infrastructure/
COPY src/AnnabaAsset.Api/AnnabaAsset.Api.csproj src/AnnabaAsset.Api/
RUN dotnet restore src/AnnabaAsset.Api/AnnabaAsset.Api.csproj
COPY src ./src
RUN dotnet publish src/AnnabaAsset.Api/AnnabaAsset.Api.csproj -c Release -o /out --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS run
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_gcServer=0
EXPOSE 8080
USER $APP_UID
# /health/ready (database answers, no migration pending) is served by the API itself and never goes through the UI proxy.
HEALTHCHECK --interval=15s --timeout=3s --start-period=120s --retries=3 \
  CMD ["dotnet", "AnnabaAsset.Api.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "AnnabaAsset.Api.dll"]
