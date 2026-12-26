# Build from the root of the repository:  docker build -f UfcX.Api/Dockerfile -t ufcx-api .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# First only what the restore needs, so it is repeated only when a package changes.
COPY UfcX.Core/UfcX.Core.csproj UfcX.Core/packages.lock.json UfcX.Core/
COPY UfcX.Api/UfcX.Api.csproj UfcX.Api/packages.lock.json UfcX.Api/
RUN dotnet restore UfcX.Api/UfcX.Api.csproj --locked-mode

COPY UfcX.Core/ UfcX.Core/
COPY UfcX.Api/ UfcX.Api/
RUN dotnet publish UfcX.Api/UfcX.Api.csproj --configuration Release --no-restore --output /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

# The volume for the scans takes its owner from this folder.
RUN mkdir -p /data/files && chown -R $APP_UID:$APP_UID /data
ENV Storage__Root=/data/files

USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "UfcX.Api.dll"]
