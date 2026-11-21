# ---- Build ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/NewsAccumulator.Web/NewsAccumulator.Web.csproj src/NewsAccumulator.Web/
RUN dotnet restore src/NewsAccumulator.Web/NewsAccumulator.Web.csproj
COPY src/ src/
RUN dotnet publish src/NewsAccumulator.Web/NewsAccumulator.Web.csproj -c Release -o /app --no-restore

# ---- Runtime ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ConnectionStrings__News="Data Source=/app/db/news.db"
COPY --from=build /app ./
# The SQLite database lives in a volume so it survives container restarts.
RUN mkdir -p /app/db && chown -R $APP_UID /app/db
VOLUME /app/db
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "NewsAccumulator.Web.dll"]
