# ==============================================================================
# Tufix CP Desk — Ultra Modern Multi-Stage Dockerfile
# Build stage -> Publish stage -> Runtime stage (distroless)
# ==============================================================================

# --- Build stage --------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src

# Restore dependencies first (layer caching)
COPY ["TufixCp.sln", "."]
COPY ["TufixCp.csproj", "./"]
COPY ["TufixCp.Domain/TufixCp.Domain.csproj", "TufixCp.Domain/"]
COPY ["TufixCp.Domain.Tests/TufixCp.Domain.Tests.csproj", "TufixCp.Domain.Tests/"]
RUN dotnet restore TufixCp.sln

# Copy the rest of the source
COPY . .
WORKDIR "/src/TufixCp.csproj"
RUN dotnet build TufixCp.csproj -c Release -o /app/build

# --- Test stage ---------------------------------------------------------------
FROM build AS test
WORKDIR /src
RUN dotnet test TufixCp.sln -c Release --no-restore --logger "trx;LogFileName=test_results.trx"

# --- Publish stage ------------------------------------------------------------
FROM build AS publish
WORKDIR /src
RUN dotnet publish TufixCp.csproj -c Release -o /app/publish \
    /p:PublishSingleFile=true \
    /p:SelfContained=true \
    /p:RuntimeIdentifier=linux-x64 \
    /p:IncludeNativeLibrariesForSelfExtract=true \
    /p:EnableCompressionInSingleFile=true \
    /p:StripSymbols=true \
    --no-restore

# --- Runtime stage (distroless, non-root) ------------------------------------
FROM mcr.microsoft.com/dotnet/runtime-deps:9.0 AS runtime
WORKDIR /app

# Create a non-root user for the service
RUN groupadd -r tufixcp && useradd -r -g tufixcp -s /sbin/nologin tufixcp

# Copy the published app
COPY --from=publish /app/publish .

# Data and simulation directories (persisted via volume)
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
    ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://127.0.0.1:5080 \
    TUFIXCP_DATA_DIR=/data \
    TUFIXCP_SIM_DIR=/data/simulation

VOLUME ["/data"]

# Run as non-root
USER tufixcp

EXPOSE 5080

HEALTHCHECK --interval=30s --timeout=3s --start-period=10s --retries=3 \
    CMD curl -sf http://127.0.0.1:5080/api/health || exit 1

ENTRYPOINT ["./TufixCp"]
