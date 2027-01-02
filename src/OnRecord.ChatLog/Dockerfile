# The chat log page as a container image. Build from the repository root:
#   docker build -f src/OnRecord.ChatLog/Dockerfile -t onrecord-chat-log .
# It only reads the chat API's log and keeps nothing itself. It doesn't start until the ChatLog:SignIn settings say who may
# read the log. See docs/chat-log-page.md and docs/containers.md.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
# Restore first, from the project files alone, so the packages layer is reused until a dependency changes.
COPY Directory.Build.props Directory.Packages.props ./
COPY src/OnRecord.Domain/OnRecord.Domain.csproj src/OnRecord.Domain/
COPY src/OnRecord.Application/OnRecord.Application.csproj src/OnRecord.Application/
COPY src/OnRecord.Infrastructure/OnRecord.Infrastructure.csproj src/OnRecord.Infrastructure/
COPY src/OnRecord.Infrastructure.AzureIdentity/OnRecord.Infrastructure.AzureIdentity.csproj src/OnRecord.Infrastructure.AzureIdentity/
COPY src/OnRecord.Infrastructure.AzureTables/OnRecord.Infrastructure.AzureTables.csproj src/OnRecord.Infrastructure.AzureTables/
COPY src/OnRecord.ServiceDefaults/OnRecord.ServiceDefaults.csproj src/OnRecord.ServiceDefaults/
COPY src/OnRecord.ChatLog/OnRecord.ChatLog.csproj src/OnRecord.ChatLog/
# Built for the image's own processor type, so it doesn't carry SQLite's native library for every platform.
ARG TARGETARCH
RUN dotnet restore src/OnRecord.ChatLog/OnRecord.ChatLog.csproj ${TARGETARCH:+--arch "$TARGETARCH"}
COPY src/ src/
RUN dotnet publish src/OnRecord.ChatLog/OnRecord.ChatLog.csproj --configuration Release --no-restore ${TARGETARCH:+--arch "$TARGETARCH"} --no-self-contained --output /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
# For a SQLite log, mount the chat API's volume here. Azure Table Storage needs no volume.
RUN mkdir -p /data && chown "$APP_UID:$APP_UID" /data
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Chat__Store__Sqlite__Path=/data/onrecord.db
# The same non-root user as the chat API, so that it can open the same file.
USER $APP_UID
EXPOSE 8080
# Probes: GET /health (ready) and GET /alive (live). Everything else needs a sign-in.
ENTRYPOINT ["dotnet", "OnRecord.ChatLog.dll"]
