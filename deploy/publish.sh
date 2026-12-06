#!/usr/bin/env bash
# Builds a self-contained Linux release of one module. No .NET installation is needed on the target.
#   ./deploy/publish.sh                      # designer for Raspberry Pi 3/4/5 with 64-bit OS
#   ./deploy/publish.sh server               # print server for Raspberry Pi (linux-arm64)
#   ./deploy/publish.sh server linux-x64     # print server for Intel/AMD Linux
#   ./deploy/publish.sh designer linux-arm   # designer for Raspberry Pi with 32-bit OS
set -euo pipefail

MODULE="${1:-designer}"
RID="${2:-linux-arm64}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"

case "$MODULE" in
    designer) PROJECT=LabelPrinter.Designer; NAME=labelprinter ;;
    server)   PROJECT=LabelPrinter.PrintServer; NAME=labelprint-server ;;
    *) echo "Usage: $0 [designer|server] [runtime id]" >&2; exit 1 ;;
esac

OUT="$ROOT/dist/$NAME-$RID"
rm -rf "$OUT"
dotnet publish "$ROOT/src/$PROJECT/$PROJECT.csproj" -c Release -r "$RID" --self-contained \
    -p:PublishSingleFile=false -o "$OUT/app"
cp "$ROOT/deploy/install.sh" "$ROOT/deploy/$NAME.service" "$ROOT/deploy/99-brother-ql.rules" "$OUT/"
chmod +x "$OUT/install.sh"

tar -czf "$ROOT/dist/$NAME-$RID.tar.gz" -C "$ROOT/dist" "$NAME-$RID"
echo "Created dist/$NAME-$RID.tar.gz"
