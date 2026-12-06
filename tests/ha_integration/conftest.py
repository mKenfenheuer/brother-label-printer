"""Fixtures for the Home Assistant integration tests (pytest-homeassistant-custom-component)."""

from __future__ import annotations

import pytest

pytest_plugins = "pytest_homeassistant_custom_component"

URL = "http://pi.local:5090"
TOKEN = "secret"
SERVER_ID = "abc123"

INFO = {
    "serverId": SERVER_ID,
    "name": "Keller-Pi",
    "version": "1.0.0",
    "printers": [
        {
            "id": "000A1B234567",
            "name": "QL-600 000A1B234567",
            "model": "QL-600",
            "serial": "000A1B234567",
            "state": "ready",
            "mediaId": "62",
            "mediaName": "62 mm endless (DK-22205 / DK-44205)",
            "mediaWidthMm": 62,
            "mediaLengthMm": 0,
            "errors": [],
            "updated": "2026-12-06T14:00:00+01:00",
            "online": True,
            "canPrint": True,
        }
    ],
}


@pytest.fixture(autouse=True)
def auto_enable_custom_integrations(enable_custom_integrations):
    yield
