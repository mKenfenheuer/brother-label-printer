"""Brother label printers: status sensors, a print action and the connection list for the designer."""

from __future__ import annotations

from typing import Any

from aiohttp import web
import voluptuous as vol

from homeassistant.components import frontend
from homeassistant.components.http import KEY_HASS_USER, HomeAssistantView
from homeassistant.config_entries import ConfigEntry
from homeassistant.const import CONF_DEVICE_ID, CONF_TOKEN, CONF_URL, Platform
from homeassistant.core import HomeAssistant, ServiceCall, ServiceResponse, SupportsResponse
from homeassistant.exceptions import HomeAssistantError, ServiceValidationError
from homeassistant.helpers import config_validation as cv, device_registry as dr
from homeassistant.helpers.aiohttp_client import async_get_clientsession
from homeassistant.helpers.typing import ConfigType

from .api import PrintServerClient, PrintServerError
from .const import CONF_DESIGNER_URL, CONF_SERVER_ID, DOMAIN, MEDIA, SERVICE_PRINT_LABEL, TEMPLATES
from .coordinator import PrintServerCoordinator

PLATFORMS = [Platform.SENSOR]

CONFIG_SCHEMA = cv.config_entry_only_config_schema(DOMAIN)

type BrotherLabelConfigEntry = ConfigEntry[PrintServerCoordinator]

PRINT_SCHEMA = vol.Schema(
    {
        vol.Required(CONF_DEVICE_ID): vol.All(cv.ensure_list, [cv.string]),
        vol.Optional("title", default=""): cv.string,
        vol.Optional("number", default=""): cv.string,
        vol.Optional("contents", default=""): cv.string,
        vol.Optional("location", default=""): cv.string,
        vol.Optional("date", default=""): cv.string,
        vol.Optional("icon"): cv.string,
        vol.Optional("template"): vol.In(TEMPLATES),
        vol.Optional("media"): vol.In(MEDIA),
        vol.Optional("length_mm"): vol.All(vol.Coerce(float), vol.Range(min=20, max=500)),
        vol.Optional("copies", default=1): vol.All(vol.Coerce(int), vol.Range(min=1, max=20)),
        vol.Optional("ignore_media_mismatch", default=False): cv.boolean,
    }
)


async def async_setup(hass: HomeAssistant, config: ConfigType) -> bool:
    """Register the print action and the HTTP view once."""
    hass.http.register_view(ServersView())

    async def handle_print(call: ServiceCall) -> ServiceResponse:
        return await _async_print(hass, call)

    hass.services.async_register(
        DOMAIN,
        SERVICE_PRINT_LABEL,
        handle_print,
        schema=PRINT_SCHEMA,
        supports_response=SupportsResponse.OPTIONAL,
    )
    return True


async def async_setup_entry(hass: HomeAssistant, entry: BrotherLabelConfigEntry) -> bool:
    client = PrintServerClient(async_get_clientsession(hass), entry.data[CONF_URL], entry.data[CONF_TOKEN])
    coordinator = PrintServerCoordinator(hass, entry, client)
    await coordinator.async_config_entry_first_refresh()
    entry.runtime_data = coordinator

    # The server itself is a device; each printer hangs off it.
    server_device = dr.async_get(hass).async_get_or_create(
        config_entry_id=entry.entry_id,
        identifiers={(DOMAIN, coordinator.server_id)},
        name=entry.title,
        manufacturer="Label print server",
        sw_version=coordinator.data.get("version"),
    )
    coordinator.server_device_id = server_device.id

    await hass.config_entries.async_forward_entry_setups(entry, PLATFORMS)
    _register_panel(hass, entry)
    entry.async_on_unload(entry.add_update_listener(_async_options_updated))
    return True


async def async_unload_entry(hass: HomeAssistant, entry: BrotherLabelConfigEntry) -> bool:
    _remove_panel(hass, entry)
    return await hass.config_entries.async_unload_platforms(entry, PLATFORMS)


async def _async_options_updated(hass: HomeAssistant, entry: BrotherLabelConfigEntry) -> None:
    await hass.config_entries.async_reload(entry.entry_id)


def _panel_path(entry: ConfigEntry) -> str:
    return f"labels-{entry.entry_id[:8].lower()}"


def _register_panel(hass: HomeAssistant, entry: ConfigEntry) -> None:
    """Sidebar entry for a designer running outside Home Assistant (the add-on brings its own)."""
    url = entry.options.get(CONF_DESIGNER_URL)
    if not url:
        return
    frontend.async_register_built_in_panel(
        hass,
        "iframe",
        sidebar_title="Labels",
        sidebar_icon="mdi:label-outline",
        frontend_url_path=_panel_path(entry),
        config={"url": url},
        require_admin=False,
    )


def _remove_panel(hass: HomeAssistant, entry: ConfigEntry) -> None:
    if entry.options.get(CONF_DESIGNER_URL):
        frontend.async_remove_panel(hass, _panel_path(entry))


def _resolve_printer(hass: HomeAssistant, device_id: str) -> tuple[PrintServerCoordinator, str]:
    """Map a printer device to its coordinator and printer id."""
    device = dr.async_get(hass).async_get(device_id)
    if device is None:
        raise ServiceValidationError(f"Unknown device {device_id}")
    for domain, identifier in device.identifiers:
        if domain != DOMAIN or "/" not in identifier:
            continue
        server_id, printer_id = identifier.split("/", 1)
        for entry in hass.config_entries.async_loaded_entries(DOMAIN):
            if entry.runtime_data.server_id == server_id:
                return entry.runtime_data, printer_id
    raise ServiceValidationError(f"Device {device.name} is not a label printer")


async def _async_print(hass: HomeAssistant, call: ServiceCall) -> ServiceResponse:
    data = call.data
    label: dict[str, Any] = {
        key: data[key] for key in ("title", "number", "contents", "location", "date") if data.get(key)
    }
    if "icon" in data:
        label["icon"] = data["icon"]
    if "template" in data:
        label["template"] = data["template"]
    if "length_mm" in data:
        label["lengthMm"] = data["length_mm"]
    request: dict[str, Any] = {
        "label": label,
        "copies": data["copies"],
        "ignoreMediaMismatch": data["ignore_media_mismatch"],
    }
    if "media" in data:
        request["media"] = data["media"]

    results = []
    for device_id in data[CONF_DEVICE_ID]:
        coordinator, printer_id = _resolve_printer(hass, device_id)
        try:
            result = await coordinator.client.print_label(printer_id, request)
        except PrintServerError as err:
            raise HomeAssistantError(f"Print server not reachable: {err}") from err
        await coordinator.async_request_refresh()
        if not result.get("success"):
            detail = f": {result['detail']}" if result.get("detail") else ""
            raise HomeAssistantError(f"Printing failed ({result.get('messageKey')}{detail})")
        results.append({"device_id": device_id, **result})
    return {"results": results} if call.return_response else None


class ServersView(HomeAssistantView):
    """GET /api/brother_label/servers - lets the Label Designer add-on use all configured servers."""

    url = "/api/brother_label/servers"
    name = "api:brother_label:servers"
    requires_auth = True

    async def get(self, request: web.Request) -> web.Response:
        hass: HomeAssistant = request.app["hass"]
        user = request[KEY_HASS_USER]
        if not user.is_admin:
            return self.json_message("Admin required", status_code=403)
        servers = [
            {
                "entry_id": entry.entry_id,
                "name": entry.title,
                "url": entry.data[CONF_URL],
                "token": entry.data[CONF_TOKEN],
                "server_id": entry.data.get(CONF_SERVER_ID),
            }
            for entry in hass.config_entries.async_entries(DOMAIN)
        ]
        return self.json(servers)
