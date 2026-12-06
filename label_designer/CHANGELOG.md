# Changelog

## 1.0.2

- Print jobs with several labels end as soon as the last label is out. The printer dropped the completion messages of earlier labels while the job was still being sent, so the server waited for its timeout. The server now reads the status messages while it sends, and also treats the printer going back to "waiting for data" as the end of the job.
- The designer waits for a print server as long as the job needs. A fixed 10-second limit on every request cut off jobs with several labels ("print server not reachable").

## 1.0.1

- Printer state returns to "ready" as soon as the last label is printed. Status messages that arrived in one USB transfer were lost, so the server waited for its timeout.
- The integration polls every 2 seconds while a printer is printing.

## 1.0.0

- Label designer in the sidebar (ingress)
- Brother QL printers on the Home Assistant host via USB
- Print servers from the Brother label integration appear as printers
