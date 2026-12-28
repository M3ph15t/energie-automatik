# Energie-Automatik für Linux (KDE Plasma)

Deutsche Fassung unten.

**EN:** Linux port of the Windows tool, for KDE Plasma on Wayland. Switches the power profile with load (quiet → power saver, busy → performance), lowers the refresh rate of the built-in display on battery, reports power hogs that compute in the background for five minutes, keeps a battery ledger and a nine-minute comparison measurement in watts. Tray icon in the panel, window on click. No admin rights, no network, data stays in `daten/` next to the scripts.

Requirements: Python 3 with PySide6 and python-dbus, KDE Plasma with `kscreen-doctor`, `power-profiles-daemon` and UPower on D-Bus.

Run: `python3 energie_automatik.py` (tray icon; window on click). Stop: `python3 energie_automatik.py --beenden` (restores the previous profile and refresh rate). Autostart: `./einrichten.sh` installs a systemd user service and a start-menu entry. Test: `python3 selbsttest.py`.

---

**Deutsch:** Linux-Fassung des Windows-Werkzeugs für KDE Plasma unter Wayland. Schaltet den Energieprofil nach Last (Ruhe → Sparen, viel Last → Leistung), senkt im Akkubetrieb die Bildrate des eingebauten Bildschirms, meldet Stromfresser, die fünf Minuten im Hintergrund rechnen, führt eine Akku-Bilanz und eine Neun-Minuten-Vergleichsmessung in Watt. Symbol in der Kontrollleiste, Fenster auf Klick. Ohne Adminrechte, ohne Netzwerk, Daten bleiben in `daten/` neben den Skripten.

Voraussetzungen: Python 3 mit PySide6 und python-dbus, KDE Plasma mit `kscreen-doctor`, `power-profiles-daemon` und UPower über D-Bus.

Start: `python3 energie_automatik.py` (Symbol in der Kontrollleiste; Fenster auf Klick). Beenden: `python3 energie_automatik.py --beenden` (stellt vorheriges Profil und Bildrate wieder her). Autostart: `./einrichten.sh` legt einen systemd-Benutzerdienst und einen Eintrag im Startmenü an. Test: `python3 selbsttest.py`.