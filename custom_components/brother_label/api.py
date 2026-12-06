"""Client for the label print server REST API (/api/v1)."""

from __future__ import annotations

from typing import Any

import aiohttp


class PrintServerError(Exception):
    """The print server could not be reached or returned an unexpected answer."""


class PrintServerAuthError(PrintServerError):
    """The print server rejected the token."""


class PrintServerClient:
    """Talks to one print server (standalone server, designer or the add-on)."""

    def __init__(self, session: aiohttp.ClientSession, url: str, token: str) -> None:
        self._session = session
        self._url = url.rstrip("/")
        self._headers = {"Authorization": f"Bearer {token}"}

    @property
    def url(self) -> str:
        return self._url

    async def _request(self, method: str, path: str, json: Any = None, timeout: float = 10) -> tuple[int, Any]:
        try:
            async with self._session.request(
                method,
                f"{self._url}/api/v1{path}",
                json=json,
                headers=self._headers,
                timeout=aiohttp.ClientTimeout(total=timeout),
            ) as response:
                if response.status == 401:
                    raise PrintServerAuthError("Invalid token")
                try:
                    body = await response.json(content_type=None)
                except ValueError:
                    body = None
                return response.status, body
        except (aiohttp.ClientError, TimeoutError) as err:
            raise PrintServerError(str(err)) from err

    async def info(self) -> dict[str, Any]:
        """Server id, name, version and all printers with their status."""
        status, body = await self._request("GET", "/info")
        if status != 200 or not isinstance(body, dict) or "serverId" not in body:
            raise PrintServerError(f"Unexpected answer (HTTP {status})")
        return body

    async def print_label(self, printer_id: str, request: dict[str, Any]) -> dict[str, Any]:
        """Send a print job. Returns {success, messageKey, detail}."""
        copies = int(request.get("copies", 1))
        status, body = await self._request(
            "POST", f"/printers/{printer_id}/print", json=request, timeout=30 + 10 * copies
        )
        if not isinstance(body, dict):
            raise PrintServerError(f"Unexpected answer (HTTP {status})")
        return body
