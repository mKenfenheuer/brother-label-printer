# The Supervisor builds this add-on on the Home Assistant host with only this folder as context,
# so the source comes from the GitHub repository: tag v<version>, or main if the tag does not exist.
# Local test with the working copy:
#   docker build --build-context source=.. -t label-designer label_designer
FROM alpine:3.22 AS clone
ARG BUILD_VERSION
ARG REPOSITORY=https://github.com/mKenfenheuer/brother-label-printer.git
RUN apk add --no-cache git \
    && (git clone --depth 1 --branch "v${BUILD_VERSION}" "${REPOSITORY}" /repo \
        || git clone --depth 1 "${REPOSITORY}" /repo)

FROM scratch AS source
COPY --from=clone /repo/ /

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /build
COPY --from=source / ./
RUN find . -type d \( -name bin -o -name obj -o -name data \) -prune -exec rm -rf {} + \
    && case "$(uname -m)" in x86_64) rid=linux-x64 ;; aarch64) rid=linux-arm64 ;; *) echo "unsupported $(uname -m)"; exit 1 ;; esac \
    && dotnet publish src/LabelPrinter.Designer/LabelPrinter.Designer.csproj -c Release -r "$rid" --self-contained false \
        -p:DebugType=none -o /app \
    && rm -f /app/appsettings.Development.json /app/web.config

FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update \
    && apt-get install -y --no-install-recommends libusb-1.0-0 libfontconfig1 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app ./
# /data is the add-on's persistent folder: labels, server.json (id and token), servers.json.
ENV DataDir=/data \
    ASPNETCORE_URLS=http://0.0.0.0:5080 \
    ASPNETCORE_HTTP_PORTS= \
    DOTNET_gcServer=0
ENTRYPOINT ["dotnet", "LabelPrinter.Designer.dll"]

LABEL io.hass.type="addon" io.hass.arch="amd64|aarch64"
