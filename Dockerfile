FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props global.json .editorconfig ./
COPY src/Nilo.Domain/Nilo.Domain.csproj src/Nilo.Domain/
COPY src/Nilo.Infrastructure/Nilo.Infrastructure.csproj src/Nilo.Infrastructure/
COPY src/Nilo.Web/Nilo.Web.csproj src/Nilo.Web/
RUN dotnet restore src/Nilo.Web/Nilo.Web.csproj

COPY src/ src/
RUN dotnet publish src/Nilo.Web/Nilo.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb
WORKDIR /app
COPY --from=build /app .
RUN apt-get update \
 && apt-get install -y --no-install-recommends curl \
 && rm -rf /var/lib/apt/lists/*
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Nilo.Web.dll"]
