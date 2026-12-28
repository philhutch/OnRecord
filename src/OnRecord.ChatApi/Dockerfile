# The chat API as a container image. Build from the repository root:
#   docker build -f src/OnRecord.ChatApi/Dockerfile -t onrecord-chat-api .
# The image holds no knowledge folder and no secrets: mount the folder at /knowledge (or copy it in with a site's own
# Dockerfile, FROM this image) and pass settings and keys as environment variables at run time. See docs/containers.md.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# The model for the local search, pinned by checksum in the script. First, so a code change doesn't download it again.
COPY scripts/get-search-model.sh scripts/
RUN scripts/get-search-model.sh /search-model
# Restore first, from the project files alone, so the packages layer is reused until a dependency changes.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/OnRecord.Domain/OnRecord.Domain.csproj src/OnRecord.Domain/
COPY src/OnRecord.Application/OnRecord.Application.csproj src/OnRecord.Application/
COPY src/OnRecord.Infrastructure/OnRecord.Infrastructure.csproj src/OnRecord.Infrastructure/
COPY src/OnRecord.Infrastructure.AzureIdentity/OnRecord.Infrastructure.AzureIdentity.csproj src/OnRecord.Infrastructure.AzureIdentity/
COPY src/OnRecord.Infrastructure.AzureTables/OnRecord.Infrastructure.AzureTables.csproj src/OnRecord.Infrastructure.AzureTables/
COPY src/OnRecord.Infrastructure.LocalSearch/OnRecord.Infrastructure.LocalSearch.csproj src/OnRecord.Infrastructure.LocalSearch/
COPY src/OnRecord.ServiceDefaults/OnRecord.ServiceDefaults.csproj src/OnRecord.ServiceDefaults/
COPY src/OnRecord.ChatApi/OnRecord.ChatApi.csproj src/OnRecord.ChatApi/
# Built for the image's own processor type, so it doesn't carry ONNX Runtime's native libraries for every platform.
# BuildKit sets it. Without BuildKit it's empty, and the image has the libraries for all of them.
ARG TARGETARCH
RUN dotnet restore src/OnRecord.ChatApi/OnRecord.ChatApi.csproj ${TARGETARCH:+--arch "$TARGETARCH"}
COPY src/ src/
RUN dotnet publish src/OnRecord.ChatApi/OnRecord.ChatApi.csproj --configuration Release --no-restore ${TARGETARCH:+--arch "$TARGETARCH"} --no-self-contained --output /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
# /data holds the SQLite store (Chat:Store:Provider=sqlite); mount a volume there so it outlives the container.
RUN mkdir -p /data /knowledge && chown "$APP_UID:$APP_UID" /data
COPY --from=build /app .
COPY --from=build /search-model /search-model
COPY src/OnRecord.Infrastructure.LocalSearch/licenses/all-MiniLM-L6-v2.LICENSE.txt /search-model/LICENSE.txt
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Knowledge__Path=/knowledge \
    Chat__Store__Sqlite__Path=/data/onrecord.db \
    Chat__Search__ModelPath=/search-model
# The non-root user the .NET images provide.
USER $APP_UID
EXPOSE 8080
# Probes: GET /health (ready) and GET /alive (live). Add --cleanup to run the retention cleanup once and exit.
ENTRYPOINT ["dotnet", "OnRecord.ChatApi.dll"]
