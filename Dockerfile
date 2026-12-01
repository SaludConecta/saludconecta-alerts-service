FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY SaludConecta.Alerts.sln ./
COPY src/SaludConecta.Alerts.Domain/SaludConecta.Alerts.Domain.csproj src/SaludConecta.Alerts.Domain/
COPY src/SaludConecta.Alerts.Application/SaludConecta.Alerts.Application.csproj src/SaludConecta.Alerts.Application/
COPY src/SaludConecta.Alerts.Infrastructure/SaludConecta.Alerts.Infrastructure.csproj src/SaludConecta.Alerts.Infrastructure/
COPY src/SaludConecta.Alerts.Interfaces/SaludConecta.Alerts.Interfaces.csproj src/SaludConecta.Alerts.Interfaces/

RUN dotnet restore src/SaludConecta.Alerts.Interfaces/SaludConecta.Alerts.Interfaces.csproj

COPY src/ src/
RUN dotnet publish src/SaludConecta.Alerts.Interfaces/SaludConecta.Alerts.Interfaces.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "SaludConecta.Alerts.Interfaces.dll"]
