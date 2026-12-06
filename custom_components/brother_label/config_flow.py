"""Setup wizard: connect printers through a print server or through USB on the Home Assistant host."""

from __future__ import annotations

import logging
from typing import Any

import voluptuous as vol

from homeassistant.config_entries import ConfigEntry, ConfigFlow, ConfigFlowResult, OptionsFlow
from homeassistant.const import CONF_TOKEN, CONF_URL
from homeassistant.core import HomeAssistant, callback
from homeassistant.helpers.aiohttp_client import async_get_clientsession
from homeassistant.helpers.service_info.hassio import HassioServiceInfo

from .api import PrintServerAuthError, PrintServerClient, PrintServerError
from .const import CONF_DESIGNER_URL, CONF_SERVER_ID, CONF_SOURCE_TYPE, DOMAIN, SOURCE_ADDON, SOURCE_SERVER

_LOGGER = logging.getLogger(__name__)

ADDON_REPOSITORY = "https://github.com/mKenfenheuer/brother-label-printer"


async def _validate(hass: HomeAssistant, url: str, token: str) -> dict[str, Any]:
    """Connect once; raises PrintServerError / PrintServerAuthError."""
    client = PrintServerClient(async_get_clientsession(hass), url, token)
    return await client.info()


def _normalize_url(url: str) -> str:
    url = url.strip().rstrip("/")
    if not url.startswith(("http://", "https://")):
        url = f"http://{url}"
    return url


async def _addon_discovery(hass: HomeAssistant) -> dict[str, Any] | None:
    """The Label Designer add-on announces itself through Supervisor discovery."""
    try:
        from homeassistant.helpers.hassio import is_hassio  # noqa: PLC0415
    except ImportError:  # before 2024.11
        from homeassistant.components.hassio import is_hassio  # noqa: PLC0415
    if not is_hassio(hass):
        return None
    from homeassistant.components.hassio import get_supervisor_client  # noqa: PLC0415

    try:
        discoveries = await get_supervisor_client(hass).discovery.list()
    except Exception:  # noqa: BLE001 - Supervisor may be unavailable; fall back to instructions
        _LOGGER.debug("Reading Supervisor discovery failed", exc_info=True)
        return None
    for discovery in discoveries:
        if discovery.service == DOMAIN:
            return dict(discovery.config)
    return None


class BrotherLabelConfigFlow(ConfigFlow, domain=DOMAIN):
    """One config entry per print server."""

    VERSION = 1

    def __init__(self) -> None:
        self._discovery: dict[str, Any] | None = None

    @staticmethod
    @callback
    def async_get_options_flow(config_entry: ConfigEntry) -> OptionsFlow:
        return BrotherLabelOptionsFlow()

    async def async_step_user(self, user_input: dict[str, Any] | None = None) -> ConfigFlowResult:
        """Choose how the printers are connected."""
        return self.async_show_menu(step_id="user", menu_options=["server", "usb"])

    async def async_step_server(self, user_input: dict[str, Any] | None = None) -> ConfigFlowResult:
        """Printers attached to another computer that runs the print server or the designer."""
        errors: dict[str, str] = {}
        if user_input is not None:
            url = _normalize_url(user_input[CONF_URL])
            token = user_input[CONF_TOKEN].strip()
            try:
                info = await _validate(self.hass, url, token)
            except PrintServerAuthError:
                errors["base"] = "invalid_auth"
            except PrintServerError:
                errors["base"] = "cannot_connect"
            else:
                await self.async_set_unique_id(info["serverId"])
                self._abort_if_unique_id_configured(updates={CONF_URL: url, CONF_TOKEN: token})
                return self.async_create_entry(
                    title=info.get("name") or url,
                    data={
                        CONF_URL: url,
                        CONF_TOKEN: token,
                        CONF_SERVER_ID: info["serverId"],
                        CONF_SOURCE_TYPE: SOURCE_SERVER,
                    },
                )

        schema = vol.Schema(
            {
                vol.Required(CONF_URL, default=(user_input or {}).get(CONF_URL, "http://")): str,
                vol.Required(CONF_TOKEN): str,
            }
        )
        return self.async_show_form(step_id="server", data_schema=schema, errors=errors)

    async def async_step_usb(self, user_input: dict[str, Any] | None = None) -> ConfigFlowResult:
        """Printers plugged into the Home Assistant host; the Label Designer add-on drives them."""
        discovery = await _addon_discovery(self.hass)
        if discovery is None:
            return self.async_abort(
                reason="addon_missing",
                description_placeholders={"repository": ADDON_REPOSITORY},
            )
        self._discovery = discovery
        return await self.async_step_addon_confirm()

    async def async_step_hassio(self, discovery_info: HassioServiceInfo) -> ConfigFlowResult:
        """The add-on announced itself after it started."""
        self._discovery = dict(discovery_info.config)
        await self.async_set_unique_id(self._discovery.get("server_id"))
        self._abort_if_unique_id_configured(
            updates={CONF_URL: self._addon_url(), CONF_TOKEN: self._discovery.get("token", "")}
        )
        return await self.async_step_addon_confirm()

    def _addon_url(self) -> str:
        assert self._discovery is not None
        return f"http://{self._discovery['host']}:{self._discovery.get('port', 5080)}"

    async def async_step_addon_confirm(self, user_input: dict[str, Any] | None = None) -> ConfigFlowResult:
        assert self._discovery is not None
        url = self._addon_url()
        token = self._discovery.get("token", "")
        if user_input is None:
            self._set_confirm_only()
            return self.async_show_form(
                step_id="addon_confirm",
                description_placeholders={"name": self._discovery.get("name", "Label Designer")},
            )

        try:
            info = await _validate(self.hass, url, token)
        except PrintServerError:
            return self.async_abort(reason="cannot_connect")

        await self.async_set_unique_id(info["serverId"])
        self._abort_if_unique_id_configured(updates={CONF_URL: url, CONF_TOKEN: token})
        return self.async_create_entry(
            title=f"{info.get('name', 'Label Designer')} (USB)",
            data={
                CONF_URL: url,
                CONF_TOKEN: token,
                CONF_SERVER_ID: info["serverId"],
                CONF_SOURCE_TYPE: SOURCE_ADDON,
            },
        )

    async def async_step_reauth(self, entry_data: dict[str, Any]) -> ConfigFlowResult:
        return await self.async_step_reauth_confirm()

    async def async_step_reauth_confirm(self, user_input: dict[str, Any] | None = None) -> ConfigFlowResult:
        """The token changed on the server."""
        entry = self._get_reauth_entry()
        errors: dict[str, str] = {}
        if user_input is not None:
            try:
                await _validate(self.hass, entry.data[CONF_URL], user_input[CONF_TOKEN].strip())
            except PrintServerAuthError:
                errors["base"] = "invalid_auth"
            except PrintServerError:
                errors["base"] = "cannot_connect"
            else:
                return self.async_update_reload_and_abort(
                    entry, data_updates={CONF_TOKEN: user_input[CONF_TOKEN].strip()}
                )
        return self.async_show_form(
            step_id="reauth_confirm",
            data_schema=vol.Schema({vol.Required(CONF_TOKEN): str}),
            errors=errors,
            description_placeholders={"url": entry.data[CONF_URL]},
        )


class BrotherLabelOptionsFlow(OptionsFlow):
    """Optional sidebar link to a designer that runs outside Home Assistant."""

    async def async_step_init(self, user_input: dict[str, Any] | None = None) -> ConfigFlowResult:
        if user_input is not None:
            url = user_input.get(CONF_DESIGNER_URL, "").strip()
            return self.async_create_entry(data={CONF_DESIGNER_URL: _normalize_url(url) if url else ""})

        current = self.config_entry.options.get(CONF_DESIGNER_URL, "")
        return self.async_show_form(
            step_id="init",
            data_schema=vol.Schema({vol.Optional(CONF_DESIGNER_URL, default=current): str}),
        )
