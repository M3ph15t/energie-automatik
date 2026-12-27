# Energie-Automatik

English | [Deutsch](README.de.md)

Switches the Windows 11 power mode by load: it saves power when idle and gives full performance when you need it.
On battery it also lowers the refresh rate of the laptop display, reports power hogs, and measures what these
steps really save on your own device. It has a window and a notification area icon and needs no admin rights.

![Window](docs/window.png)

## Quick start

1. Install the **.NET Desktop Runtime** version 8 or later (x64) if you don't have it
   ([download](https://dotnet.microsoft.com/download/dotnet)).
2. Download the ZIP from the [releases](../../releases/latest) and extract it.
3. In the extracted folder, run:
   ```powershell
   powershell -ExecutionPolicy Bypass -File einrichten.ps1
   ```
4. The program starts in **dry run** mode: it leaves the power mode alone and only logs what it would do. If that
   looks right, select **Automatic** in the window.

To build it yourself, install the .NET SDK 8 or later and run `einrichten.ps1` in the repository. To uninstall, run
`einrichten.ps1 -Entfernen`; this removes the startup and Start menu entries.

**Language:** German if the Windows display language is German, otherwise English. You can change it in the window under
"Sprache / Language", and for the setup script with `-Sprache en` or `-Sprache de`. File, folder and switch names are German.

## Features

| | |
|---|---|
| **Power mode by load** | Idle → Best power efficiency, medium load → Balanced, high CPU or graphics load → Best performance. Switches up after 3 s and back after 45 s of idling. Separate limits for plugged in and battery |
| **Apps and games** | Games in exclusive full screen switch up immediately, everything else is detected by load. You can assign a mode to individual apps, including "Always save power" |
| **Refresh rate on battery** | Built-in display only. The default is the lowest rate Windows offers for it. When plugged in and in games (including borderless ones), the normal rate applies |
| **Power hog reports** | On battery, reports apps that keep the CPU busy in the background for five minutes. Closes nothing. You can exclude apps and whole folders |
| **Battery usage** | Power draw of the whole laptop as reported by the battery, remaining time, averages when idle and under load |
| **Run comparison** | Alternates for nine minutes between the low and the normal refresh rate and between efficiency and Best performance, then shows the difference in watts |
| **Desktop Window Manager watchdog** | If `dwm` keeps one core busy for a minute, a brief refresh rate change gets it unstuck |

If you change the power mode yourself, automatic mode pauses until you select "Resume automatic mode". "Off" and "Exit"
restore the previous state. The refresh rate is never saved permanently; after a crash, the next start cleans up.

## Supported devices

Windows 11, x64. On first start, the defaults adapt to the device: the CPU threshold to the number of threads, the
refresh rate to the display. The program skips whatever a device can't do:

- **Graphics load:** in watts if Windows offers a "GPU Power" counter and there is only one graphics card
  (AMD laptops), otherwise as utilization in percent, like in Task Manager.
- **Chip power:** display only, from "Socket Power" (AMD) or "RAPL_Package0_PKG" (Intel). If both are missing, a dash is shown.
- **Refresh rate:** if the display offers only one rate, it stays unchanged.
- **Power mode:** only works with the "Balanced" power plan. If Windows can't switch it, the history says so.
- **Battery usage:** requires a battery that reports its discharge rate.

Developed and tested on an AMD laptop. **Intel devices and devices with a second graphics card have not been tested yet**,
and neither have measurements on real battery power; that part has only been checked with a simulated battery.

## Data

Everything stays local in the `daten` folder next to the EXE: `einstellungen.json` (settings), `bilanz.json` (battery
usage), `verlauf.log` (history). The program makes no network connections.

## Testing

| Switch | Purpose |
|---|---|
| `--selbsttest <file>` | decision logic and one real measurement, switches nothing |
| `--bildratentest <file>` | briefly cycles through the refresh rates (visible) |
| `--als-akku` | simulates battery power with made-up consumption; add `--schnell` for time lapse |
| `--gpu-prozent` | graphics load in percent instead of watts |
| `--bild <PNG>` | saves a picture of the window |
| `--daten <folder>` | separate data folder, use it with all tests |
| `--sprache auto\|de\|en` | language for this start, overrides the setting |
| `--sprachtest <source folder> <file>` | finds texts in the source code without an English translation (`quelle\Englisch.cs`) |
| `--beenden` | exits the running program cleanly |

License: MIT
