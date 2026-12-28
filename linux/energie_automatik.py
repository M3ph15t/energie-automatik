#!/usr/bin/env python3
"""Energie-Automatik für KDE Plasma: Symbol in der Kontrollleiste, Fenster auf Klick.

Aufruf:  energie_automatik.py            Dienst starten (macht energie-automatik.service) bzw. Fenster des laufenden öffnen
         energie_automatik.py --fenster  dasselbe, Fenster gleich zeigen
         energie_automatik.py --beenden  laufenden Dienst sauber beenden (vorheriges Energieprofil und Bildrate zurück)
         --daten <Ordner>                anderer Datenordner (Tests)
"""
import signal
import sys
from pathlib import Path

HIER = Path(__file__).resolve().parent
sys.path.insert(0, str(HIER.parent / "gemeinsam"))

import dbus
import dbus.service
from PySide6.QtCore import QPointF, Qt, QTimer
from PySide6.QtGui import QActionGroup, QBrush, QColor, QIcon, QPainter, QPixmap, QPolygonF
from PySide6.QtWidgets import QApplication, QMenu, QSystemTrayIcon

import plasma
from modell import LEISTUNG, MITTEL, NAME, SPAREN, Einstellungen, Melder, zahl

DIENST, PFAD = "io.github.m3ph15t.EnergieAutomatik.App", "/App"
FARBE = {SPAREN: "#22A559", MITTEL: "#4C8DF6", LEISTUNG: "#F08A24", None: "#80808A"}


def symbol(farbe):
    b = QPixmap(64, 64)
    b.fill(Qt.GlobalColor.transparent)
    p = QPainter(b)
    p.setRenderHint(QPainter.RenderHint.Antialiasing)
    p.setPen(Qt.PenStyle.NoPen)
    p.setBrush(QBrush(QColor(farbe)))
    p.drawEllipse(2, 2, 60, 60)
    p.setBrush(QBrush(Qt.GlobalColor.white))
    p.drawPolygon(QPolygonF([QPointF(x * 2, y * 2) for x, y in
                             ((18, 4.5), (8.5, 18), (15, 18), (13.5, 27.5), (23.5, 13.5), (17, 13.5))]))
    p.end()
    return QIcon(b)


class Schnittstelle(dbus.service.Object):
    """Damit ein zweiter Start nur das Fenster holt."""

    def __init__(self, app, bus):
        self.app = app
        super().__init__(bus, PFAD)

    @dbus.service.method(DIENST)
    def Zeigen(self):
        QTimer.singleShot(0, self.app.oeffne)

    @dbus.service.method(DIENST)
    def Beenden(self):
        QTimer.singleShot(0, QApplication.quit)


class App:
    def __init__(self, daten):
        from steuerung import Steuerung
        self.p = plasma.Protokoll(daten / "verlauf.log")
        self.e = Einstellungen.laden(daten / "einstellungen.json", self.p.schreibe)
        self.s = Steuerung(self.e, self.p, daten)
        self.s.melde = self.melde
        self.fenster, self._bild, self._ids = None, "", {}
        self.symbole = {f: symbol(f) for f in FARBE.values()}
        self.menue = QMenu()
        self.menue.addAction("Fenster öffnen", self.oeffne)
        self.menue.addSeparator()
        g = QActionGroup(self.menue)
        self.wahl = {}
        for b, t in (("Automatik", "Automatik"), ("Probe", "Probebetrieb"), ("Aus", "Aus")):
            a = self.menue.addAction(t, lambda b=b: self.s.wechsle_betrieb(b))
            a.setCheckable(True)
            g.addAction(a)
            self.wahl[b] = a
        self.menue.addSeparator()
        self.menue.addAction("Beenden", QApplication.quit)
        self.leiste = QSystemTrayIcon(self.symbole[FARBE[None]])
        self.leiste.setContextMenu(self.menue)
        self.leiste.activated.connect(lambda g: self.oeffne() if g == QSystemTrayIcon.ActivationReason.Trigger else None)
        self.s.takt.connect(self.zeige)
        self.zeige()
        self.leiste.show()
        self.bus = dbus.SessionBus()
        self.bus.add_signal_receiver(self._aktion, "ActionInvoked", "org.freedesktop.Notifications")

    def zeige(self):
        """Nur bei Änderungen zeichnen: jede Änderung am Symbol weckt die Kontrollleiste."""
        f = FARBE[None if self.e.betrieb == "Aus" or self.s.von_hand else self.s.ziel]
        t = "Energie-Automatik\n" + ("Probe: " if self.e.betrieb == "Probe" else "") \
            + (NAME[self.s.ziel] if self.s.ziel is not None else "–") + (" (von Hand)" if self.s.von_hand else "")
        if (f, t) != self._bild:
            self._bild = (f, t)
            self.leiste.setIcon(self.symbole[f])
            self.leiste.setToolTip(t)
        a = self.wahl[self.e.betrieb]
        if not a.isChecked():
            a.setChecked(True)

    def oeffne(self):
        if self.fenster is None:
            from fenster import Fenster         # erst bei Bedarf laden
            self.fenster = Fenster(self.s, self.symbole[FARBE[MITTEL]], self._zu)
            self.s.offen = True
            self.fenster.show()
            self.s._schritt()
        self.fenster.setWindowState(self.fenster.windowState() & ~Qt.WindowState.WindowMinimized)
        self.fenster.raise_()
        self.fenster.activateWindow()

    def _zu(self):
        self.s.offen, self.fenster = False, None

    def melde(self, name, kerne):
        try:
            n = dbus.Interface(self.bus.get_object("org.freedesktop.Notifications", "/org/freedesktop/Notifications"),
                               "org.freedesktop.Notifications")
            nr = n.Notify("Energie-Automatik", 0, "battery-caution", name,
                          f"Rechnet seit {Melder.MINUTEN} Minuten im Hintergrund und belegt im Schnitt {zahl(kerne)} Kerne. Das kostet Akku.",
                          ["nie", "Nie melden"], {}, 60000)
            self._ids[int(nr)] = name
        except dbus.DBusException as x:
            self.p.schreibe(f"Meldung nicht möglich: {x.get_dbus_message()}")

    def _aktion(self, nr, was):
        name = self._ids.pop(int(nr), None)
        if name and was == "nie" and name not in self.e.nie_melden:
            self.e.nie_melden.append(name)
            self.e.speichern()
            self.p.schreibe(f"Wird nie gemeldet: {name}")
            if self.fenster:
                self.fenster.zeige_nie()


def main():
    a = sys.argv[1:]
    daten = Path(a[a.index("--daten") + 1]) if "--daten" in a else HIER / "daten"
    app = QApplication(sys.argv[:1])
    app.setApplicationName("Energie-Automatik")
    app.setDesktopFileName("energie-automatik")
    app.setQuitOnLastWindowClosed(False)
    bus = dbus.SessionBus()
    if bus.name_has_owner(DIENST):
        o = dbus.Interface(bus.get_object(DIENST, PFAD), DIENST)
        o.Beenden() if "--beenden" in a else o.Zeigen()
        return 0
    if "--beenden" in a:
        return 0
    name = dbus.service.BusName(DIENST, bus)
    t = App(daten)
    _dienst = (name, Schnittstelle(t, bus))
    # Python verarbeitet Signale erst, wenn wieder Python-Code läuft: der Takt (spätestens nach 5 s) erledigt das,
    # für schnelles Beenden sorgt zusätzlich der Weckruf über einen Socket.
    weckruf(app)
    if "--fenster" in a:
        t.oeffne()
    r = app.exec()
    t.s.ende()
    t.leiste.hide()
    return r


def weckruf(app):
    import socket
    from PySide6.QtCore import QSocketNotifier
    lesen, schreiben = socket.socketpair()
    schreiben.setblocking(False)
    signal.set_wakeup_fd(schreiben.fileno())
    n = QSocketNotifier(lesen.fileno(), QSocketNotifier.Type.Read, app)
    n.activated.connect(lambda *_: lesen.recv(64))
    app._weckruf = (lesen, schreiben, n)
    for s in (signal.SIGTERM, signal.SIGINT):
        signal.signal(s, lambda *_: app.quit())


if __name__ == "__main__":
    sys.exit(main())
