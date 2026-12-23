FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

COPY ExamDuty.sln Directory.Build.props global.json ./
COPY src/ExamDuty.Core/ExamDuty.Core.csproj src/ExamDuty.Core/
COPY src/ExamDuty.Infrastructure/ExamDuty.Infrastructure.csproj src/ExamDuty.Infrastructure/
COPY src/ExamDuty.Web/ExamDuty.Web.csproj src/ExamDuty.Web/
COPY tests/ExamDuty.Tests/ExamDuty.Tests.csproj tests/ExamDuty.Tests/
RUN dotnet restore ExamDuty.sln

COPY src/ src/
RUN dotnet publish src/ExamDuty.Web/ExamDuty.Web.csproj --configuration Release --no-restore --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
RUN apt-get update \
    && apt-get install --yes --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER $APP_UID
HEALTHCHECK --interval=30s --timeout=3s --start-period=10s --retries=3 \
    CMD curl --fail --silent http://localhost:8080/health || exit 1
ENTRYPOINT ["dotnet", "ExamDuty.Web.dll"]
