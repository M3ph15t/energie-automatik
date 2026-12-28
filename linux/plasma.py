"""Gemeinsames für KDE-Plasma-Werkzeuge (Wayland).

- Vordergrund: meldet das aktive Fenster. Wayland verrät das normalen Programmen nicht, deshalb lädt
  die Klasse ein kleines KWin-Skript, das jeden Wechsel per D-Bus zurückmeldet. Es wird nichts abgefragt,
  im Leerlauf kostet das also nichts. Das Skript liegt nur zur Laufzeit in KWin, kwinrc bleibt unberührt.
- Protokoll: Textdatei mit Zeitstempel, kürzt sich selbst.
- Bus-Helfer für dbus-python. Die GLib-Schleife läuft in Qt mit (Qt nutzt unter Linux GLib).
"""
import json
import os
import time
from collections import deque
from pathlib import Path

import dbus
import dbus.service
from dbus.mainloop.glib import DBusGMainLoop

DBusGMainLoop(set_as_default=True)

SKRIPT = """
// Von %(name)s zur Laufzeit geladen: meldet das aktive Fenster per D-Bus.
let letztes = null;
function melde() {
    const w = workspace.activeWindow;
    let fuellt = false;
    if (w && w.output) {
        const f = w.frameGeometry, b = w.output.geometry;
        fuellt = f.x <= b.x && f.y <= b.y && f.x + f.width >= b.x + b.width && f.y + f.height >= b.y + b.height;
    }
    const tisch = !w || w.desktopWindow || w.dock;
    callDBus("%(dienst)s", "/Vordergrund", "io.github.m3ph15t.Vordergrund", "Melde",
        tisch ? "" : String(w.resourceClass), tisch ? 0 : w.pid, !tisch && (w.fullScreen || fuellt), tisch ? "" : String(w.caption));
}
function wechsel(w) {
    if (letztes) {
        try { letztes.fullScreenChanged.disconnect(melde); letztes.frameGeometryChanged.disconnect(melde); } catch (e) {}
    }
    letztes = w;
    // Lageänderungen nur bei Vollbildwechseln wichtig; randlose Spiele melden sich über frameGeometryChanged
    if (w) { w.fullScreenChanged.connect(melde); w.frameGeometryChanged.connect(melde); }
    melde();
}
workspace.windowActivated.connect(wechsel);
wechsel(workspace.activeWindow);
"""


class Vordergrund(dbus.service.Object):
    """klasse, pid, vollbild, titel des aktiven Fensters; geaendert(self) wird bei jedem Wechsel gerufen."""

    def __init__(self, dienst, geaendert=None):
        self.klasse, self.pid, self.vollbild, self.titel = "", 0, False, ""
        self.bekannt = False
        self._geaendert = geaendert
        self._skript = "m3ph15t-" + dienst.rsplit(".", 1)[-1].lower()
        self._dienst = dienst
        self._bus = dbus.SessionBus()
        self._busname = dbus.service.BusName(dienst, self._bus)
        super().__init__(self._bus, "/Vordergrund")
        # auch nach einem Neustart von KWin wieder laden
        self._bus.watch_name_owner("org.kde.KWin", lambda besitzer: self._lade() if besitzer else None)

    def _lade(self):
        ordner = Path(os.environ.get("XDG_RUNTIME_DIR", "/tmp"))
        datei = ordner / f"{self._skript}.js"
        datei.write_text(SKRIPT % {"name": self._skript, "dienst": self._dienst}, encoding="utf-8")
        try:
            s = dbus.Interface(self._bus.get_object("org.kde.KWin", "/Scripting"), "org.kde.kwin.Scripting")
            s.unloadScript(self._skript, signature="s")
            nr = int(s.loadScript(str(datei), self._skript, signature="ss"))
            dbus.Interface(self._bus.get_object("org.kde.KWin", f"/Scripting/Script{nr}"), "org.kde.kwin.Script").run()
        except dbus.DBusException as e:
            print("KWin-Skript nicht geladen:", e.get_dbus_message(), flush=True)

    def entladen(self):
        try:
            dbus.Interface(self._bus.get_object("org.kde.KWin", "/Scripting"), "org.kde.kwin.Scripting").unloadScript(self._skript)
        except dbus.DBusException:
            pass

    @dbus.service.method("io.github.m3ph15t.Vordergrund", in_signature="sibs")
    def Melde(self, klasse, pid, vollbild, titel):
        neu = (str(klasse), int(pid), bool(vollbild))
        self.titel = str(titel)
        if self.bekannt and neu == (self.klasse, self.pid, self.vollbild):
            return
        self.bekannt = True
        self.klasse, self.pid, self.vollbild = neu
        if self._geaendert:
            self._geaendert(self)


def eigenschaft(bus, dienst, pfad, schnittstelle, name):
    """Eine D-Bus-Eigenschaft lesen, None wenn es den Dienst nicht gibt."""
    try:
        return dbus.Interface(bus.get_object(dienst, pfad), "org.freedesktop.DBus.Properties").Get(schnittstelle, name)
    except dbus.DBusException:
        return None


def prozessname(pid):
    """Programmname zu einer PID (Dateiname ohne Pfad, klein), '' wenn unbekannt."""
    try:
        return os.path.basename(os.readlink(f"/proc/{pid}/exe")).removesuffix(" (deleted)").lower()
    except OSError:
        try:
            return Path(f"/proc/{pid}/comm").read_text().strip().lower()
        except OSError:
            return ""


class Protokoll:
    def __init__(self, datei, zeilen=2000, groesse=512 * 1024):
        self.datei, self.zeilen, self.groesse = Path(datei), zeilen, groesse
        self.letzte = deque(maxlen=60)
        self.neu = None  # Rückruf fürs Fenster

    def schreibe(self, text):
        self.letzte.appendleft(time.strftime("%H:%M:%S   ") + text)
        try:
            self.datei.parent.mkdir(parents=True, exist_ok=True)
            if self.datei.exists() and self.datei.stat().st_size > self.groesse:
                alt = self.datei.read_text(encoding="utf-8").splitlines()[-self.zeilen:]
                self.datei.write_text("\n".join(alt) + "\n", encoding="utf-8")
            with self.datei.open("a", encoding="utf-8") as f:
                f.write(time.strftime("%Y-%m-%d %H:%M:%S  ") + text + "\n")
        except OSError as e:
            print("Protokoll nicht schreibbar:", e, flush=True)
        if self.neu:
            self.neu()


def speichere_json(datei, daten):
    """Erst daneben schreiben, dann tauschen: Ein Absturz hinterlässt nie eine halbe Datei."""
    datei = Path(datei)
    datei.parent.mkdir(parents=True, exist_ok=True)
    neu = datei.with_name(datei.name + ".neu")
    neu.write_text(json.dumps(daten, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    os.replace(neu, datei)
