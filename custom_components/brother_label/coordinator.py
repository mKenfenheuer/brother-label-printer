"""Polls a print server for its printers."""

from __future__ import annotations

import logging
from typing import Any

from homeassistant.config_entries import ConfigEntry
from homeassistant.core import HomeAssistant
from homeassistant.exceptions import ConfigEntryAuthFailed
from homeassistant.helpers.update_coordinator import DataUpdateCoordinator, UpdateFailed

from .api import PrintServerAuthError, PrintServerClient, PrintServerError
from .const import DOMAIN, SCAN_INTERVAL

_LOGGER = logging.getLogger(__name__)


class PrintServerCoordinator(DataUpdateCoordinator[dict[str, Any]]):
    """Holds the latest /info answer of one print server."""

    config_entry: ConfigEntry

    def __init__(self, hass: HomeAssistant, entry: ConfigEntry, client: PrintServerClient) -> None:
        super().__init__(
            hass,
            _LOGGER,
            config_entry=entry,
            name=f"{DOMAIN} {entry.title}",
            update_interval=SCAN_INTERVAL,
        )
        self.client = client
        self.server_device_id: str | None = None

    async def _async_update_data(self) -> dict[str, Any]:
        try:
            return await self.client.info()
        except PrintServerAuthError as err:
            raise ConfigEntryAuthFailed(str(err)) from err
        except PrintServerError as err:
            raise UpdateFailed(str(err)) from err

    @property
    def server_id(self) -> str:
        return self.data["serverId"] if self.data else self.config_entry.unique_id or ""

    @property
    def printers(self) -> dict[str, dict[str, Any]]:
        """Printers keyed by id."""
        if not self.data:
            return {}
        return {p["id"]: p for p in self.data.get("printers", [])}
