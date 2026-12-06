"""Constants for the Brother Label Printer integration."""

from __future__ import annotations

from datetime import timedelta

DOMAIN = "brother_label"

CONF_SERVER_ID = "server_id"
CONF_SOURCE_TYPE = "source_type"
CONF_DESIGNER_URL = "designer_url"

SOURCE_SERVER = "server"
SOURCE_ADDON = "addon"

SCAN_INTERVAL = timedelta(seconds=10)
PRINTING_SCAN_INTERVAL = timedelta(seconds=2)

PRINTER_STATES = ["ready", "printing", "no_media", "error", "offline"]

TEMPLATES = ["classic", "number", "qr", "text", "compact"]

MEDIA = [
    "62", "54", "50", "38", "29", "12",
    "62x100", "62x29", "52x29", "39x48", "38x90", "29x90", "29x42", "23x23", "17x87", "17x54",
    "d58", "d24",
]

SERVICE_PRINT_LABEL = "print_label"
