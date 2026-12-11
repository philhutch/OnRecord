# The MCP server as a container image. Build from the repository root:
#   docker build -f src/OnRecord.McpServer/Dockerfile -t onrecord-mcp-server .
# The image holds no knowledge folder: mount it at /knowledge (or copy it in with a site's own Dockerfile, FROM this
# image). It calls no model and keeps no data, so it needs no secrets and no volume. See docs/containers.md.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props ./
COPY src/OnRecord.Domain/OnRecord.Domain.csproj src/OnRecord.Domain/
COPY src/OnRecord.Application/OnRecord.Application.csproj src/OnRecord.Application/
COPY src/OnRecord.Infrastructure/OnRecord.Infrastructure.csproj src/OnRecord.Infrastructure/
COPY src/OnRecord.ServiceDefaults/OnRecord.ServiceDefaults.csproj src/OnRecord.ServiceDefaults/
COPY src/OnRecord.McpServer/OnRecord.McpServer.csproj src/OnRecord.McpServer/
RUN dotnet restore src/OnRecord.McpServer/OnRecord.McpServer.csproj
COPY src/ src/
RUN dotnet publish src/OnRecord.McpServer/OnRecord.McpServer.csproj --configuration Release --no-restore --output /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN mkdir -p /knowledge
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Knowledge__Path=/knowledge
USER $APP_UID
EXPOSE 8080
# Probes: GET /health (ready) and GET /alive (live). MCP clients connect to /mcp.
ENTRYPOINT ["dotnet", "OnRecord.McpServer.dll"]
