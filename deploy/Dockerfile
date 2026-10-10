FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Budgee.slnx ./
COPY backend/ ./backend/
RUN dotnet restore backend/Budgee.Api/Budgee.Api.csproj --locked-mode
RUN dotnet publish backend/Budgee.Api/Budgee.Api.csproj -c Release --no-restore -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Budgee.Api.dll"]
