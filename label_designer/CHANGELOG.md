# Changelog

## 1.0.5

- No more sideways scrolling on phones. The printer list in the print bar and the box list was as wide as its longest entry and pushed the page to 455 px; long entries are now cut off.
- The label preview on phones uses almost the full screen width, so a 94 mm label at 50 % fits a 390 px screen.

## 1.0.4

- On phones the label preview is hidden by default; "Show label" brings it back together with snap and zoom.
- The default zoom on phones is 50 %.

## 1.0.3

- The designer works on phones and in the Home Assistant app: a compact top bar, the label fitted to the screen width, the print bar pinned to the bottom, larger touch targets, and no zooming into fields on iOS. The box list and the printer list use one column.
- Print jobs are sent in one transfer again. 1.0.2 split them into pieces with a short timeout; cancelling a piece could corrupt the job, and the printer stopped after the first label.
- The printer's pause between two labels no longer counts as the end of the job, so the state stays "printing" until the last label is out.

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
