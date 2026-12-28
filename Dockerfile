FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props global.json .editorconfig ./
COPY src/Nilo.Domain/Nilo.Domain.csproj src/Nilo.Domain/
COPY src/Nilo.Infrastructure/Nilo.Infrastructure.csproj src/Nilo.Infrastructure/
COPY src/Nilo.Web/Nilo.Web.csproj src/Nilo.Web/
RUN dotnet restore src/Nilo.Web/Nilo.Web.csproj

COPY src/ src/
RUN dotnet publish src/Nilo.Web/Nilo.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Nilo.Web.dll"]
