# Label Designer

The add-on puts the label designer into the Home Assistant sidebar under **Labels**. You design labels for storage boxes there and print them on Brother QL printers, for example a QL-600 with a 62 mm roll.

## Printers

The designer prints on two kinds of printers:

- **USB on the Home Assistant host.** Plug the printer into the host and start the add-on. It finds every Brother QL printer on its own and shows it under **Printers**.
- **Print servers on other computers.** Add them in the **Brother label printer** integration (Settings → Devices & services). The designer loads them from the integration every 30 seconds. On a print server's own page you can also add one directly, without the integration.

## Integration

After its start, the add-on announces itself to Home Assistant. A notification offers to set up the **Brother label printer** integration for the USB printers of the add-on. Confirm it, and every printer gets a status sensor, a sensor for the loaded roll and the action `brother_label.print_label`.

The integration is not part of the add-on. Install it through HACS (custom repository `https://github.com/mKenfenheuer/brother-label-printer`, type Integration) and restart Home Assistant.

Example: print a label from a script.

```yaml
action: brother_label.print_label
data:
  device_id: 0123456789abcdef
  title: Karneval
  contents: Kostüme, Perücken, Hüte
  location: Keller, Regal 2
  icon: party-popper
```

## Options

**Name** Shown in the integration and on other designers that use this add-on as print server.

**API token** Protects the print server API on port 5080. Leave it empty and the add-on generates a token on first start; it appears in the add-on log. The integration receives the token automatically.

## Network

The designer itself is only reachable through the sidebar. Port 5080 is disabled by default. Enable it if a designer or a script on another computer should print on the USB printers of this host, then connect with `http://<home-assistant-host>:5080` and the API token.

## Data

Labels, the server id and the token live in the add-on's `/data` folder. Home Assistant backups include it.

## Limits

- The add-on builds from source on first install. On a Raspberry Pi this takes several minutes.
- Supported printers: Brother QL models with a 62 mm print head connected by USB (QL-500 to QL-820NWB). Only the QL-600 was tested on real hardware. The wide models (QL-1050, QL-1060N, QL-1100 series) are not supported.
- Two-colour printing (red/black rolls) is not supported.
