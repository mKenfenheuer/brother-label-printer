# Changelog

## 1.0.1

- Printer state returns to "ready" as soon as the last label is printed. Status messages that arrived in one USB transfer were lost, so the server waited for its timeout.
- The integration polls every 2 seconds while a printer is printing.

## 1.0.0

- Label designer in the sidebar (ingress)
- Brother QL printers on the Home Assistant host via USB
- Print servers from the Brother label integration appear as printers
