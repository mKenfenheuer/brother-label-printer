"""Tests for the setup wizard, sensors, the print action and the server list view."""

from __future__ import annotations

from http import HTTPStatus
from unittest.mock import AsyncMock, patch

from pytest_homeassistant_custom_component.common import MockConfigEntry

from homeassistant import config_entries
from homeassistant.core import HomeAssistant
from homeassistant.data_entry_flow import FlowResultType
from homeassistant.exceptions import HomeAssistantError
from homeassistant.helpers import device_registry as dr
from homeassistant.helpers.service_info.hassio import HassioServiceInfo
import pytest

from custom_components.brother_label.const import DOMAIN

from .conftest import INFO, SERVER_ID, TOKEN, URL

PRINTER_SERIAL = "000A1B234567"


def _entry() -> MockConfigEntry:
    return MockConfigEntry(
        domain=DOMAIN,
        title="Keller-Pi",
        unique_id=SERVER_ID,
        data={"url": URL, "token": TOKEN, "server_id": SERVER_ID, "source_type": "server"},
    )


async def _setup(hass: HomeAssistant, aioclient_mock) -> MockConfigEntry:
    aioclient_mock.get(f"{URL}/api/v1/info", json=INFO)
    entry = _entry()
    entry.add_to_hass(hass)
    assert await hass.config_entries.async_setup(entry.entry_id)
    await hass.async_block_till_done()
    return entry


def _printer_device(hass: HomeAssistant, entry: MockConfigEntry) -> dr.DeviceEntry:
    return dr.async_get(hass).async_get_device_by_identifier((DOMAIN, f"{SERVER_ID}/{PRINTER_SERIAL}"), entry.entry_id)


async def test_server_flow_creates_entry(hass: HomeAssistant, aioclient_mock) -> None:
    aioclient_mock.get(f"{URL}/api/v1/info", json=INFO)
    result = await hass.config_entries.flow.async_init(DOMAIN, context={"source": config_entries.SOURCE_USER})
    assert result["type"] is FlowResultType.MENU
    result = await hass.config_entries.flow.async_configure(result["flow_id"], {"next_step_id": "server"})
    assert result["step_id"] == "server"
    result = await hass.config_entries.flow.async_configure(result["flow_id"], {"url": "pi.local:5090/", "token": TOKEN})
    assert result["type"] is FlowResultType.CREATE_ENTRY
    assert result["title"] == "Keller-Pi"
    assert result["data"]["url"] == URL
    assert result["result"].unique_id == SERVER_ID


async def test_server_flow_wrong_token(hass: HomeAssistant, aioclient_mock) -> None:
    aioclient_mock.get(f"{URL}/api/v1/info", status=401)
    result = await hass.config_entries.flow.async_init(DOMAIN, context={"source": config_entries.SOURCE_USER})
    result = await hass.config_entries.flow.async_configure(result["flow_id"], {"next_step_id": "server"})
    result = await hass.config_entries.flow.async_configure(result["flow_id"], {"url": URL, "token": "bad"})
    assert result["type"] is FlowResultType.FORM
    assert result["errors"] == {"base": "invalid_auth"}


async def test_server_flow_unreachable(hass: HomeAssistant, aioclient_mock) -> None:
    aioclient_mock.get(f"{URL}/api/v1/info", exc=TimeoutError)
    result = await hass.config_entries.flow.async_init(DOMAIN, context={"source": config_entries.SOURCE_USER})
    result = await hass.config_entries.flow.async_configure(result["flow_id"], {"next_step_id": "server"})
    result = await hass.config_entries.flow.async_configure(result["flow_id"], {"url": URL, "token": TOKEN})
    assert result["errors"] == {"base": "cannot_connect"}


async def test_usb_without_addon_explains_setup(hass: HomeAssistant) -> None:
    result = await hass.config_entries.flow.async_init(DOMAIN, context={"source": config_entries.SOURCE_USER})
    result = await hass.config_entries.flow.async_configure(result["flow_id"], {"next_step_id": "usb"})
    assert result["type"] is FlowResultType.ABORT
    assert result["reason"] == "addon_missing"


async def test_usb_with_addon_discovery(hass: HomeAssistant, aioclient_mock) -> None:
    addon_url = "http://abcd1234-label-designer:5080"
    aioclient_mock.get(f"{addon_url}/api/v1/info", json={**INFO, "serverId": "addon1", "name": "Label Designer"})
    discovery = {"host": "abcd1234-label-designer", "port": 5080, "token": "addontoken", "server_id": "addon1", "name": "Label Designer"}
    with patch("custom_components.brother_label.config_flow._addon_discovery", AsyncMock(return_value=discovery)):
        result = await hass.config_entries.flow.async_init(DOMAIN, context={"source": config_entries.SOURCE_USER})
        result = await hass.config_entries.flow.async_configure(result["flow_id"], {"next_step_id": "usb"})
    assert result["step_id"] == "addon_confirm"
    result = await hass.config_entries.flow.async_configure(result["flow_id"], {})
    assert result["type"] is FlowResultType.CREATE_ENTRY
    assert result["data"]["url"] == addon_url
    assert result["data"]["source_type"] == "addon"


async def test_usb_reads_supervisor_discovery(hass: HomeAssistant, aioclient_mock) -> None:
    """Runs the real lookup with a mocked Supervisor client."""
    from types import SimpleNamespace

    addon_url = "http://abcd1234-label-designer:5080"
    aioclient_mock.get(f"{addon_url}/api/v1/info", json={**INFO, "serverId": "addon1"})
    entries = [
        SimpleNamespace(service="mqtt", config={"host": "core-mosquitto"}),
        SimpleNamespace(service=DOMAIN, config={"host": "abcd1234-label-designer", "port": 5080, "token": "t", "server_id": "addon1"}),
    ]
    supervisor = SimpleNamespace(discovery=SimpleNamespace(list=AsyncMock(return_value=entries)))
    with (
        patch("homeassistant.helpers.hassio.is_hassio", return_value=True),
        patch("homeassistant.components.hassio.get_supervisor_client", return_value=supervisor),
    ):
        result = await hass.config_entries.flow.async_init(DOMAIN, context={"source": config_entries.SOURCE_USER})
        result = await hass.config_entries.flow.async_configure(result["flow_id"], {"next_step_id": "usb"})
    assert result["step_id"] == "addon_confirm"
    assert result["description_placeholders"]["name"] == "Label Designer"


async def test_hassio_discovery(hass: HomeAssistant, aioclient_mock) -> None:
    aioclient_mock.get("http://addon-host:5080/api/v1/info", json={**INFO, "serverId": "addon1"})
    info = HassioServiceInfo(
        config={"host": "addon-host", "port": 5080, "token": "t", "server_id": "addon1", "name": "Label Designer"},
        name="Label Designer",
        slug="label_designer",
        uuid="1234",
    )
    result = await hass.config_entries.flow.async_init(DOMAIN, context={"source": config_entries.SOURCE_HASSIO}, data=info)
    assert result["step_id"] == "addon_confirm"
    result = await hass.config_entries.flow.async_configure(result["flow_id"], {})
    assert result["type"] is FlowResultType.CREATE_ENTRY
    assert result["result"].unique_id == "addon1"


async def test_sensors(hass: HomeAssistant, aioclient_mock) -> None:
    await _setup(hass, aioclient_mock)
    status = hass.states.get("sensor.ql_600_000a1b234567_status")
    assert status is not None
    assert status.state == "ready"
    assert status.attributes["media_id"] == "62"
    roll = hass.states.get("sensor.ql_600_000a1b234567_loaded_roll")
    assert roll.state == "62 mm endless (DK-22205 / DK-44205)"


async def test_print_label_action(hass: HomeAssistant, aioclient_mock) -> None:
    entry = await _setup(hass, aioclient_mock)
    aioclient_mock.post(
        f"{URL}/api/v1/printers/{PRINTER_SERIAL}/print",
        json={"success": True, "messageKey": "print.done"},
    )
    device = _printer_device(hass, entry)
    response = await hass.services.async_call(
        DOMAIN,
        "print_label",
        {"device_id": device.id, "title": "Ski", "contents": "Jacken, Helme", "icon": "snowflake", "copies": 2},
        blocking=True,
        return_response=True,
    )
    assert response["results"][0]["success"] is True
    sent = [call for call in aioclient_mock.mock_calls if call[0] == "POST"][0][2]
    assert sent["label"] == {"title": "Ski", "contents": "Jacken, Helme", "icon": "snowflake"}
    assert sent["copies"] == 2


async def test_print_label_failure_raises(hass: HomeAssistant, aioclient_mock) -> None:
    entry = await _setup(hass, aioclient_mock)
    aioclient_mock.post(
        f"{URL}/api/v1/printers/{PRINTER_SERIAL}/print",
        status=422,
        json={"success": False, "messageKey": "perr.mediaMismatch", "detail": "62 mm endless"},
    )
    device = _printer_device(hass, entry)
    with pytest.raises(HomeAssistantError, match="mediaMismatch"):
        await hass.services.async_call(DOMAIN, "print_label", {"device_id": device.id, "title": "x"}, blocking=True)


async def test_servers_view_lists_connections(hass: HomeAssistant, aioclient_mock, hass_client) -> None:
    await _setup(hass, aioclient_mock)
    client = await hass_client()
    response = await client.get("/api/brother_label/servers")
    assert response.status == HTTPStatus.OK
    body = await response.json()
    assert body[0]["url"] == URL
    assert body[0]["token"] == TOKEN
    assert body[0]["server_id"] == SERVER_ID


async def test_servers_view_requires_admin(hass: HomeAssistant, aioclient_mock, hass_client, hass_admin_user) -> None:
    await _setup(hass, aioclient_mock)
    hass_admin_user.groups = []
    client = await hass_client()
    response = await client.get("/api/brother_label/servers")
    assert response.status == HTTPStatus.FORBIDDEN


async def test_printer_hangs_off_server(hass: HomeAssistant, aioclient_mock) -> None:
    entry = await _setup(hass, aioclient_mock)
    registry = dr.async_get(hass)
    server = registry.async_get_device_by_identifier((DOMAIN, SERVER_ID), entry.entry_id)
    printer = _printer_device(hass, entry)
    assert printer.via_device_id == server.id
    assert printer.model == "QL-600"


async def test_auth_failure_starts_reauth(hass: HomeAssistant, aioclient_mock) -> None:
    aioclient_mock.get(f"{URL}/api/v1/info", status=401)
    entry = _entry()
    entry.add_to_hass(hass)
    assert not await hass.config_entries.async_setup(entry.entry_id)
    await hass.async_block_till_done()
    assert entry.state is config_entries.ConfigEntryState.SETUP_ERROR
    flows = hass.config_entries.flow.async_progress_by_handler(DOMAIN)
    assert flows and flows[0]["context"]["source"] == config_entries.SOURCE_REAUTH

    aioclient_mock.clear_requests()
    aioclient_mock.get(f"{URL}/api/v1/info", json=INFO)
    result = await hass.config_entries.flow.async_configure(flows[0]["flow_id"], {"token": "new-token"})
    assert result["type"] is FlowResultType.ABORT
    assert result["reason"] == "reauth_successful"
    assert entry.data["token"] == "new-token"


async def test_options_add_sidebar_panel(hass: HomeAssistant, aioclient_mock) -> None:
    entry = await _setup(hass, aioclient_mock)
    result = await hass.config_entries.options.async_init(entry.entry_id)
    result = await hass.config_entries.options.async_configure(result["flow_id"], {"designer_url": "pi.local:5080"})
    assert result["type"] is FlowResultType.CREATE_ENTRY
    await hass.async_block_till_done()
    assert entry.options["designer_url"] == "http://pi.local:5080"
    panels = hass.data["frontend_panels"]
    panel = panels[f"labels-{entry.entry_id[:8].lower()}"]
    assert panel.config["url"] == "http://pi.local:5080"


async def test_polls_faster_while_printing(hass: HomeAssistant, aioclient_mock) -> None:
    entry = await _setup(hass, aioclient_mock)
    coordinator = entry.runtime_data
    assert coordinator.update_interval.total_seconds() == 10

    printing = {**INFO, "printers": [{**INFO["printers"][0], "state": "printing"}]}
    aioclient_mock.clear_requests()
    aioclient_mock.get(f"{URL}/api/v1/info", json=printing)
    await coordinator.async_refresh()
    assert coordinator.update_interval.total_seconds() == 2
    assert hass.states.get("sensor.ql_600_000a1b234567_status").state == "printing"

    aioclient_mock.clear_requests()
    aioclient_mock.get(f"{URL}/api/v1/info", json=INFO)
    await coordinator.async_refresh()
    assert coordinator.update_interval.total_seconds() == 10


async def test_unload(hass: HomeAssistant, aioclient_mock) -> None:
    entry = await _setup(hass, aioclient_mock)
    assert await hass.config_entries.async_unload(entry.entry_id)
    assert entry.state is config_entries.ConfigEntryState.NOT_LOADED
