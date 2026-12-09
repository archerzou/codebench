# Sandbox image for the algorithms grader (build plan 2.8, guide 03 "Sandbox images").
#
#   docker build -f sandbox-images/algorithms.Dockerfile -t codebench-sandbox-algorithms:dev .
#
# Contains only the .NET runtime and the published runner — NO problems or tests (ADR 0005): the worker pipes the
# versioned bundle + the learner's code into stdin. The worker starts it with no network, a read-only root, a tmpfs
# /tmp, all capabilities dropped and pids/memory/CPU limits (SB-01); this image is built to run under exactly that.

# ---------- build: publish the runner (+ Contracts), ReadyToRun for fast start-up ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
WORKDIR /src

# Restore first (cached until a project file or package version changes). Analyzer settings come along, so the
# image build enforces the same warnings-as-errors rules as CI.
COPY ["Directory.Packages.props", "Directory.Build.props", ".editorconfig", "./"]
COPY ["src/Contracts/Contracts.csproj", "src/Contracts/"]
COPY ["src/Sandbox.Runner/Sandbox.Runner.csproj", "src/Sandbox.Runner/"]

RUN case "$TARGETARCH" in \
      amd64|"") echo linux-x64 > /rid ;; \
      arm64)    echo linux-arm64 > /rid ;; \
      *) echo "unsupported TARGETARCH '$TARGETARCH'" >&2; exit 1 ;; \
    esac \
 && dotnet restore src/Sandbox.Runner/Sandbox.Runner.csproj -r "$(cat /rid)" -p:PublishReadyToRun=true

COPY ["src/Contracts/", "src/Contracts/"]
COPY ["src/Sandbox.Runner/", "src/Sandbox.Runner/"]

# Framework-dependent (the runtime image provides .NET); ReadyToRun precompiles the runner and Roslyn, so a fresh
# container doesn't spend seconds JIT-compiling the compiler before every submission.
RUN dotnet publish src/Sandbox.Runner/Sandbox.Runner.csproj -c Release -r "$(cat /rid)" --self-contained false \
      -p:PublishReadyToRun=true -p:UseAppHost=false --no-restore -o /out

# ---------- runtime: chiseled — no shell, no package manager, nothing to live off after an escape ----------
FROM mcr.microsoft.com/dotnet/runtime:10.0-noble-chiseled

ENV DOTNET_TieredPGO=0 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
    DOTNET_EnableDiagnostics=0 \
    HOME=/tmp

COPY --from=build /out /opt/runner

# Non-root (SB-01): a uid with no entry and no home; the worker also passes --user 10001.
USER 10001
WORKDIR /tmp
ENTRYPOINT ["dotnet", "/opt/runner/CodeBench.Sandbox.Runner.dll", "--grader", "algorithms"]
