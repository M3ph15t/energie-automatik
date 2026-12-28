#!/usr/bin/env bash
# Richtet den Autostart ein: systemd-Benutzerdienst und Eintrag im Startmenü.
# Aufruf aus dem Ordner der Linux-Fassung.
set -euo pipefail
HIER="$(cd "$(dirname "$0")" && pwd)"
mkdir -p "$HOME/.config/systemd/user" "$HOME/.local/share/applications"
sed "s|@HIER@|$HIER|g" "$HIER/energie-automatik.service" > "$HOME/.config/systemd/user/energie-automatik.service"
sed "s|@HIER@|$HIER|g" "$HIER/energie-automatik.desktop" > "$HOME/.local/share/applications/energie-automatik.desktop"
systemctl --user daemon-reload
systemctl --user enable --now energie-automatik.service
echo "Eingerichtet. Beenden: energie_automatik.py --beenden"