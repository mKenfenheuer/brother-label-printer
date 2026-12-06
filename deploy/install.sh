#!/usr/bin/env bash
# Installs a published module on Linux (e.g. Raspberry Pi OS) as a systemd service.
# Run from the unpacked release folder: sudo ./install.sh
set -euo pipefail

if [[ $EUID -ne 0 ]]; then
    echo "Please run with sudo." >&2
    exit 1
fi

HERE="$(cd "$(dirname "$0")" && pwd)"

if [[ -f "$HERE/app/LabelPrinter.PrintServer" ]]; then
    NAME=labelprint-server; BINARY=LabelPrinter.PrintServer; PORT=5090
else
    NAME=labelprinter; BINARY=LabelPrinter.Designer; PORT=5080
fi
APP_DIR="/opt/$NAME"

if command -v apt-get >/dev/null; then
    apt-get install -y libusb-1.0-0 libfontconfig1
fi

getent group plugdev >/dev/null || groupadd --system plugdev
id labelprinter >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin --groups plugdev labelprinter

mkdir -p "$APP_DIR"
cp -R "$HERE/app/." "$APP_DIR/"
chmod +x "$APP_DIR/$BINARY"

cp "$HERE/99-brother-ql.rules" /etc/udev/rules.d/
udevadm control --reload-rules
udevadm trigger --subsystem-match=usb

cp "$HERE/$NAME.service" /etc/systemd/system/
systemctl daemon-reload
systemctl enable --now "$NAME"
sleep 3

ADDRESS="http://$(hostname -I | awk '{print $1}'):$PORT"
if [[ $NAME == labelprint-server ]]; then
    echo "Installed. Print server URL: $ADDRESS"
    echo "API token: journalctl -u $NAME | grep 'API token' | tail -1"
else
    echo "Installed. Open $ADDRESS in a browser."
fi
echo "Data: /var/lib/$NAME"
