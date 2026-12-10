# Build from the repo root: docker build -f src/Worker/Dockerfile .
# The grading worker: NATS + the sandbox daemon (DOCKER_HOST) only — no database, Clerk or payment anything (AR-02).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Contracts/ src/Contracts/
COPY src/Worker/ src/Worker/
RUN dotnet publish src/Worker -c Release -o /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:10.0
# The image's built-in non-root user (uid 1654). Not 10001: that uid is for the sandboxes the worker starts.
USER $APP_UID
COPY --from=build /out /app
ENTRYPOINT ["dotnet", "/app/CodeBench.Worker.dll"]
