# The MCP server as a container image. Build from the repository root:
#   docker build -f src/OnRecord.McpServer/Dockerfile -t onrecord-mcp-server .
# The image holds no knowledge folder: mount it at /knowledge (or copy it in with a site's own Dockerfile, FROM this
# image). It keeps no data and needs no secrets or volume. Local search is off by default (zero startup or memory cost);
# set Mcp__Search__ModelPath=/search-model to turn on the optional search_record tool. See docs/containers.md and docs/search.md.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# The model for optional local search, pinned by checksum in the script. First, so a code change doesn't download it again.
COPY scripts/get-search-model.sh scripts/
RUN scripts/get-search-model.sh /search-model
COPY Directory.Build.props Directory.Packages.props ./
COPY src/OnRecord.Domain/OnRecord.Domain.csproj src/OnRecord.Domain/
COPY src/OnRecord.Application/OnRecord.Application.csproj src/OnRecord.Application/
COPY src/OnRecord.Infrastructure/OnRecord.Infrastructure.csproj src/OnRecord.Infrastructure/
COPY src/OnRecord.Infrastructure.LocalSearch/OnRecord.Infrastructure.LocalSearch.csproj src/OnRecord.Infrastructure.LocalSearch/
COPY src/OnRecord.ServiceDefaults/OnRecord.ServiceDefaults.csproj src/OnRecord.ServiceDefaults/
COPY src/OnRecord.McpServer/OnRecord.McpServer.csproj src/OnRecord.McpServer/
# Built for the image's own processor type, so it doesn't carry ONNX Runtime's native libraries for every platform.
ARG TARGETARCH
RUN dotnet restore src/OnRecord.McpServer/OnRecord.McpServer.csproj ${TARGETARCH:+--arch "$TARGETARCH"}
COPY src/ src/
RUN dotnet publish src/OnRecord.McpServer/OnRecord.McpServer.csproj --configuration Release --no-restore ${TARGETARCH:+--arch "$TARGETARCH"} --no-self-contained --output /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN mkdir -p /knowledge
COPY --from=build /app .
COPY --from=build /search-model /search-model
COPY src/OnRecord.Infrastructure.LocalSearch/licenses/all-MiniLM-L6-v2.LICENSE.txt /search-model/LICENSE.txt
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Knowledge__Path=/knowledge
USER $APP_UID
EXPOSE 8080
# Probes: GET /health (ready) and GET /alive (live). MCP clients connect to /mcp.
ENTRYPOINT ["dotnet", "OnRecord.McpServer.dll"]
