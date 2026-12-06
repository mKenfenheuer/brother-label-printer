"""Printer status and loaded roll as sensors."""

from __future__ import annotations

from typing import Any

from homeassistant.components.sensor import SensorDeviceClass, SensorEntity
from homeassistant.core import HomeAssistant, callback
from homeassistant.helpers.device_registry import DeviceInfo
from homeassistant.helpers.entity_platform import AddConfigEntryEntitiesCallback
from homeassistant.helpers.update_coordinator import CoordinatorEntity

from . import BrotherLabelConfigEntry
from .const import DOMAIN, PRINTER_STATES
from .coordinator import PrintServerCoordinator


async def async_setup_entry(
    hass: HomeAssistant,
    entry: BrotherLabelConfigEntry,
    async_add_entities: AddConfigEntryEntitiesCallback,
) -> None:
    coordinator = entry.runtime_data
    known: set[str] = set()

    @callback
    def add_new_printers() -> None:
        """Printers can be plugged in later; add entities when they appear."""
        new = [pid for pid in coordinator.printers if pid not in known]
        if not new:
            return
        known.update(new)
        entities: list[SensorEntity] = []
        for pid in new:
            entities.append(PrinterStatusSensor(coordinator, pid))
            entities.append(LoadedRollSensor(coordinator, pid))
        async_add_entities(entities)

    add_new_printers()
    entry.async_on_unload(coordinator.async_add_listener(add_new_printers))


def _via_server(coordinator: PrintServerCoordinator) -> dict[str, Any]:
    """Link the printer to the server device (via_device_id since HA 2026.8, via_device before)."""
    if "via_device_id" in DeviceInfo.__annotations__ and coordinator.server_device_id:
        return {"via_device_id": coordinator.server_device_id}
    return {"via_device": (DOMAIN, coordinator.server_id)}


class PrinterEntity(CoordinatorEntity[PrintServerCoordinator]):
    """Base for entities of one printer."""

    _attr_has_entity_name = True

    def __init__(self, coordinator: PrintServerCoordinator, printer_id: str, key: str) -> None:
        super().__init__(coordinator)
        self._printer_id = printer_id
        self._attr_unique_id = f"{coordinator.server_id}/{printer_id}/{key}"
        self._attr_translation_key = key
        printer = self.printer or {}
        self._attr_device_info = DeviceInfo(
            identifiers={(DOMAIN, f"{coordinator.server_id}/{printer_id}")},
            name=printer.get("name") or printer_id,
            manufacturer="Brother",
            model=printer.get("model"),
            serial_number=printer.get("serial") or None,
            **_via_server(coordinator),
        )

    @property
    def printer(self) -> dict[str, Any] | None:
        return self.coordinator.printers.get(self._printer_id)

    @property
    def available(self) -> bool:
        return super().available and self.printer is not None


class PrinterStatusSensor(PrinterEntity, SensorEntity):
    """ready / printing / no_media / error / offline."""

    _attr_device_class = SensorDeviceClass.ENUM
    _attr_options = PRINTER_STATES

    def __init__(self, coordinator: PrintServerCoordinator, printer_id: str) -> None:
        super().__init__(coordinator, printer_id, "status")

    @property
    def native_value(self) -> str | None:
        printer = self.printer
        return printer.get("state") if printer else None

    @property
    def extra_state_attributes(self) -> dict[str, Any]:
        printer = self.printer or {}
        return {
            "errors": printer.get("errors", []),
            "error_key": printer.get("errorKey"),
            "media_id": printer.get("mediaId"),
            "model": printer.get("model"),
            "serial": printer.get("serial"),
        }


class LoadedRollSensor(PrinterEntity, SensorEntity):
    """The DK roll in the printer, e.g. "62 mm endless (DK-22205 / DK-44205)"."""

    def __init__(self, coordinator: PrintServerCoordinator, printer_id: str) -> None:
        super().__init__(coordinator, printer_id, "loaded_roll")

    @property
    def native_value(self) -> str | None:
        printer = self.printer
        return printer.get("mediaName") if printer else None

    @property
    def extra_state_attributes(self) -> dict[str, Any]:
        printer = self.printer or {}
        return {
            "media_id": printer.get("mediaId"),
            "width_mm": printer.get("mediaWidthMm"),
            "length_mm": printer.get("mediaLengthMm"),
        }
