#!/usr/bin/env bash
# Starts a module on macOS or Linux with an installed .NET 10 SDK.
#   ./run.sh            # label designer with its own USB printers, http://localhost:5080
#   ./run.sh server     # headless print server, http://localhost:5090
# macOS needs libusb once: brew install libusb
set -euo pipefail
cd "$(dirname "$0")"

case "${1:-designer}" in
    designer) project=src/LabelPrinter.Designer ;;
    server)   project=src/LabelPrinter.PrintServer ;;
    *) echo "Usage: $0 [designer|server] [-- app arguments]" >&2; exit 1 ;;
esac
shift || true
exec dotnet run --project "$project" -c Release -- "$@"
