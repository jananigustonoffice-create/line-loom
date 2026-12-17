FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY LineLoom/LineLoom.csproj LineLoom/
RUN dotnet restore LineLoom/LineLoom.csproj
COPY LineLoom/ LineLoom/
RUN dotnet publish LineLoom/LineLoom.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
# DataProtection-Keys: the keys that sign login cookies; docker-compose keeps the folder in a volume.
# tzdata: "today" must be the Sri Lankan date. fonts: the Excel downloads measure text to size their columns.
RUN apt-get update \
    && apt-get install -y --no-install-recommends tzdata fontconfig fonts-dejavu-core fonts-liberation \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /home/app/.aspnet/DataProtection-Keys \
    && chown -R $APP_UID /home/app/.aspnet
ENV TZ=Asia/Colombo \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "LineLoom.dll"]
