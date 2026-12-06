# Box Labels for Brother QL Printers

Design labels for storage boxes, such as sports clothing, carnival costumes or old dishes, and print them on Brother QL label printers. The project runs on macOS and Linux, including a Raspberry Pi, and as a Home Assistant add-on.

The C# part uses ASP.NET Core Blazor Server (.NET 10) and contains no custom JavaScript and no npm packages. The server renders every label with SkiaSharp at the printer's 300 dpi and reduces it to black and white. The browser shows exactly this bitmap, so the preview matches the printed label dot for dot.

## Modules

| Module | Folder | Purpose |
|--------|--------|---------|
| Label designer | `src/LabelPrinter.Designer` | Web UI for designing, saving and printing labels. Drives USB printers on its own machine and prints on any number of print servers. |
| Print server | `src/LabelPrinter.PrintServer` | Headless service without UI. Exposes the USB printers of its machine through a token-protected REST API. |
| Core library | `src/LabelPrinter.Core` | Printer protocol, libusb binding, renderer, templates and the print server API. Both apps use it. |
| Home Assistant add-on | `label_designer` | Runs the designer in the Home Assistant sidebar and drives printers on the Home Assistant host. |
| Home Assistant integration | `custom_components/brother_label` | Setup wizard for print servers, status sensors per printer and the action `brother_label.print_label`. |

Typical setups:

- **One computer:** the designer alone, printer on USB.
- **Printer in the cellar:** a Raspberry Pi next to the printer runs the print server; the designer runs on a Mac or in Home Assistant and prints through the Pi.
- **Home Assistant:** the add-on serves the designer in the sidebar. The integration connects print servers and USB printers of the add-on, and the designer prints on all of them.

```
 Browser ──► Designer (Mac, Pi or HA add-on) ──USB──► QL-600
                 │
                 └──HTTP + token──► Print server (Pi) ──USB──► QL-600, QL-700 …
                                         ▲
 Home Assistant integration ─────────────┘  sensors, print action
```

## Features

**Designer** Each box has a title, number, contents, location, date and an unprinted note. Five templates arrange these fields automatically: classic, big number, with QR code, text only and compact for narrow tapes. Elements can be moved with the mouse, resized at the corners and nudged with the arrow keys. The available element types are text, icon, QR code, frame, line and image.

**Placeholders** Texts and QR codes can use `{title}`, `{number}`, `{contents}`, `{location}` and `{date}`; the German forms `{titel}`, `{nummer}`, `{inhalt}`, `{ort}` and `{datum}` work as well. Text fields shrink automatically to fit their box, so a long title such as "Weihnachtsdekoration" stays on the label.

**Icons** The picker contains the 2,500 Lucide icons. A curated set has German search words, so "Geschirr" finds cups and cutlery, and "Karneval" finds masks and party poppers.

**Box list** The "Boxes" page lists all saved labels with a preview and full-text search ("Where are the ski jackets?"). Several labels can be printed in one go.

**Printers** The "Printers" page lists every printer: local USB printers, print servers added there and print servers from the Home Assistant integration. Each printer shows its state and the loaded roll. Printing stops before anything reaches the printer when the label design does not match the roll, for example a 29 × 90 mm design on a 62 mm endless roll.

**Languages** German and English, switchable in the top right corner.

## Run on macOS

Requirements: .NET 10 SDK and libusb.

```bash
brew install libusb
./run.sh            # designer on http://localhost:5080
./run.sh server     # print server on http://localhost:5090
```

Both listen on all interfaces, so other devices reach them at `http://<mac-name>.local:5080`. Data lives in `data/` below the project folder. The Brother printer driver for macOS is not required. Only one program can use a printer's USB interface at a time: if the designer and the print server run on the same Mac, set `Usb__Enabled=false` for the designer and add the print server on its "Printers" page.

## Install on a Raspberry Pi or another Linux machine

The release is self-contained, so the Pi needs no .NET installation. Raspberry Pi 3, 4 and 5 are supported; the Pi Zero and Pi 1 (ARMv6) are not.

1. Build the release on the Mac:

   ```bash
   ./deploy/publish.sh server               # print server, 64-bit Raspberry Pi OS
   ./deploy/publish.sh designer             # designer, 64-bit Raspberry Pi OS
   ./deploy/publish.sh server linux-arm     # 32-bit Raspberry Pi OS
   ./deploy/publish.sh designer linux-x64   # Intel/AMD Linux
   ```

2. Copy the archive to the Pi and install it:

   ```bash
   scp dist/labelprint-server-linux-arm64.tar.gz pi@raspberrypi.local:
   ssh pi@raspberrypi.local
   tar xzf labelprint-server-linux-arm64.tar.gz
   cd labelprint-server-linux-arm64
   sudo ./install.sh
   ```

`install.sh` installs `libusb-1.0-0` and `libfontconfig1`, creates the system user `labelprinter`, copies the app to `/opt/labelprint-server` (designer: `/opt/labelprinter`), installs a udev rule for USB access and starts the systemd service of the same name. Data goes to `/var/lib/labelprint-server` or `/var/lib/labelprinter`. Back up this folder to keep the box list and the server token.

The print server writes its API token to the log at every start:

```bash
journalctl -u labelprint-server | grep "API token" | tail -1
```

On Linux the kernel driver `usblp` usually claims the printer. Both apps detach it automatically when they open the printer.

## Home Assistant

The repository is both a Home Assistant add-on repository and a HACS integration.

**Add-on** Settings → Add-ons → Add-on Store → ⋮ → Repositories, add `https://github.com/mKenfenheuer/brother-label-printer` and install **Label Designer**. The Supervisor builds it from source; on a Raspberry Pi the first build takes several minutes. The designer then appears in the sidebar as **Labels**. Details: [label_designer/DOCS.md](label_designer/DOCS.md).

**Integration** In HACS, add the same URL as a custom repository of type Integration, install **Brother label printer** and restart Home Assistant. Then add the integration under Settings → Devices & services. The wizard offers two ways:

- **Print server:** URL (`http://raspberrypi.local:5090`) and API token of a print server or a designer.
- **USB on this Home Assistant host:** uses the printers of the Label Designer add-on. The add-on also announces itself, so Home Assistant offers this step on its own after the add-on starts.

Each printer becomes a device with a status sensor (`ready`, `printing`, `no_media`, `error`, `offline`) and a sensor for the loaded roll. The action prints a label with one of the templates:

```yaml
action: brother_label.print_label
data:
  device_id: 0123456789abcdef
  title: Karneval
  number: "12"
  contents: Kostüme, Perücken, Hüte
  location: Keller, Regal 2
  icon: party-popper
  template: classic
  copies: 1
```

Without `media`, the label fits the loaded roll. On endless rolls `length_mm` sets the length (default 100 mm). The designer in the add-on loads all print servers from the integration, so a server needs to be set up only once. For a designer outside Home Assistant, the integration options take its URL and add it to the sidebar.

## Print server API

The print server and the designer (for its own USB printers) offer the same REST API below `/api/v1`. Every request needs the header `Authorization: Bearer <token>`.

| Request | Answer |
|---------|--------|
| `GET /api/v1/info` | Server id, name, version and all printers with state and loaded roll |
| `GET /api/v1/printers` | Printers only |
| `GET /api/v1/printers/{id}` | One printer; the id is the serial number |
| `POST /api/v1/printers/refresh` | Query all printers now |
| `POST /api/v1/printers/{id}/print` | Print, see below |
| `GET /api/v1/media` | Known rolls |
| `GET /api/v1/templates` | Template keys |

The print request contains exactly one of `image` (base64 PNG, as wide as the printable area of the roll), `document` (a saved designer label as JSON) or `label` (fields for a template):

```bash
curl -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" \
  -d '{"label": {"title": "Ski", "contents": "Jacken, Helme", "icon": "snowflake"}, "copies": 2}' \
  http://raspberrypi.local:5090/api/v1/printers/000A1B234567/print
```

The answer is `{"success": true, "messageKey": "print.done"}`, or `success: false` with a `messageKey` such as `perr.mediaMismatch` and HTTP 422. Further fields: `media` (roll id such as `62` or `62x29`), `cutEach`, `ignoreMediaMismatch`.

The designer additionally serves its saved labels without a token: `GET /labels.json` and `GET /labels/{id}.png`.

## Configuration

Settings live in `appsettings.json` of each app and can be overridden with environment variables, for example `Usb__PollSeconds=10`.

| Setting | Default | Meaning |
|---------|---------|---------|
| `Urls` | `:5080` designer, `:5090` print server | Address and port |
| `DataDir` | – | Data folder for all settings below at once |
| `PrintServer:Name` | host name | Name shown in clients |
| `PrintServer:Token` | generated | API token; empty generates one and stores it in `server.json` |
| `Usb:Enabled` | `true` | Drive USB printers on this machine |
| `Usb:ProductId` | `0` | USB product ID; `0` accepts any Brother "QL-…" printer, `8384` (0x20C0) only the QL-600 |
| `Usb:Names` | – | Display names per serial number, e.g. `{"000A1B234567": "Keller"}` |
| `Usb:LibUsbPath` | – | Path to libusb if it is not in a standard location |
| `Usb:PollSeconds` | `5` | Status query interval |
| `Printers:Servers` | – | Designer only: fixed print servers, each with `Name`, `Url` and `Token` |

## Supported labels

The QL-600 prints up to 62 mm wide. The app knows these DK rolls:

| Type | Sizes |
|------|-------|
| Endless | 62, 54, 50, 38, 29 and 12 mm, any length from 20 to 500 mm |
| Die-cut | 62 × 100, 62 × 29, 52 × 29, 39 × 48, 38 × 90, 29 × 90, 29 × 42, 23 × 23, 17 × 87, 17 × 54 mm |
| Round | Ø 58 mm, Ø 24 mm |

For moving boxes, the 62 mm endless roll (DK-22205) at a length of 80–100 mm works well. Endless labels include a 3 mm feed margin at both ends, which the printer adds; the designer shows only the printable area. The "Darkness" slider sets the grey level below which a dot prints black. Higher values make thin lines and small text bolder.

## Development

```
src/LabelPrinter.Core/        Printing/ (libusb, status, rolls, raster encoder, USB manager),
                              Rendering/, Model/ (document, templates), Api/ (REST API, contracts)
src/LabelPrinter.Designer/    Blazor pages, printer registry (local + remote), Home Assistant link
src/LabelPrinter.PrintServer/ headless host
label_designer/               Home Assistant add-on (config.yaml, Dockerfile, DOCS.md)
custom_components/brother_label/  Home Assistant integration
tests/LabelPrinter.Tests/     protocol, rendering and API tests (in-memory server, no real prints)
tests/ha_integration/         integration tests with pytest-homeassistant-custom-component
deploy/                       publish and install scripts, systemd units, udev rule
```

```bash
dotnet test                                   # C# tests
pip install pytest-homeassistant-custom-component
pytest                                        # integration tests
docker build --build-context source=. -t label-designer label_designer   # add-on image from the working copy
```

Setting `LABEL_SAMPLES=/some/folder` makes `dotnet test` write a sample PNG for every template on every roll. A release needs the same version in `Directory.Build.props`, `label_designer/config.yaml` and `custom_components/brother_label/manifest.json`, and a Git tag `v<version>`: the add-on builds from that tag.

## Limits

The designer has no login. Anyone on the local network can open it and print, so it belongs in a home network, not on the internet. As an add-on it is only reachable through the Home Assistant sidebar. The print server API requires the token, but sends it unencrypted over HTTP. An unsaved design lives only in the open browser session and disappears when the page is reloaded.

Only the QL-600 has been tested on real hardware. Other QL models with the same 720-dot print head (QL-570, QL-700, QL-710W, QL-720NW, QL-800 series) will probably work; the wide QL-1000 series and two-colour printing are not supported. The 12 mm round label (DK-11219) is shorter than the minimum print length of 150 dots and therefore missing.

## Licences of bundled assets

- Icons: [Lucide](https://lucide.dev), ISC licence (`src/LabelPrinter.Core/Assets/icons/LICENSE`)
- Fonts: Inter, Roboto Condensed, Oswald and Bebas Neue under the SIL Open Font License 1.1; Roboto Slab and Permanent Marker under the Apache License 2.0 (`src/LabelPrinter.Core/Assets/fonts/licenses`)
