"""Takt: messen, entscheiden, schalten. Ein Regler: power-profiles-daemon (PPD) über D-Bus."""
import time

import dbus
from PySide6.QtCore import QObject, Qt, QTimer, Signal

import modell
from messung import Bildrate, Messung, akkustand
from modell import LEISTUNG, NAME, PROFIL, SPAREN, Bilanz, Entscheider, Lage, Melder, Vergleich, dauer, zahl
from plasma import Vordergrund, eigenschaft, prozessname

PPD = ("org.freedesktop.UPower.PowerProfiles", "/org/freedesktop/UPower/PowerProfiles", "org.freedesktop.UPower.PowerProfiles")
UPOWER = ("org.freedesktop.UPower", "/org/freedesktop/UPower", "org.freedesktop.UPower")
EIG = "org.freedesktop.DBus.Properties"

# Takt in Sekunden: Ruhe am Netz, Ruhe auf Akku, bei Last oder offenem Fenster
RUHE_NETZ, RUHE_AKKU, WACH = 4, 5, 1
NIE = {"kwin_wayland", "xwayland", "pipewire", "wireplumber", "plasmashell"}


class Steuerung(QObject):
    takt = Signal()

    def __init__(self, e, protokoll, daten):
        super().__init__()
        self.e, self.p = e, protokoll
        self.m, self.ent, self.melder = Messung(), Entscheider(e), Melder()
        self.bilanz = Bilanz(daten / "bilanz.json")
        self.sys = dbus.SystemBus()
        self.lage, self.ziel, self.grund, self.von_hand = Lage(), None, "startet …", False
        self.akku_info, self.vergleich, self.offen = None, None, False
        self._gesetzt = self._probe = None
        self._schonzeit = time.monotonic() + 5
        self._naechster = 0.0
        self._akku_zeit = self._fresser_zeit = 0.0
        self._vorn_menge, self._vorn_name = set(), ""
        self._laufend, self._laufend_zeit = frozenset(), 0.0
        self._hz_wunsch, self._hz_seit, self._hz_spiel, self._hz_fehlt = None, 0.0, "", False
        self._sperre = None

        self.akku = bool(eigenschaft(self.sys, *UPOWER, "OnBattery"))
        self.profil = str(eigenschaft(self.sys, *PPD, "ActiveProfile") or "")
        self.halter = len(eigenschaft(self.sys, *PPD, "ActiveProfileHolds") or [])
        self.verfuegbar = {str(x["Profile"]) for x in (eigenschaft(self.sys, *PPD, "Profiles") or [])}
        self.sys.add_signal_receiver(self._upower, "PropertiesChanged", EIG, UPOWER[0], UPOWER[1])
        self.sys.add_signal_receiver(self._ppd, "PropertiesChanged", EIG, PPD[0], PPD[1])
        self.vg = Vordergrund("io.github.m3ph15t.EnergieAutomatik", self._fensterwechsel)
        self.melde = None       # (Text, Name) -> Benachrichtigung

        self.p.schreibe(f"gestartet, Betrieb: {e.betrieb}"
                        + ("" if self.profil else ", power-profiles-daemon antwortet nicht")
                        + ("" if self.m.hat_watt else ", kein Wattzähler für die Grafik"))
        if e.betrieb == "Automatik":
            self._merke_original()
        self._uhr = QTimer(self, timerType=Qt.TimerType.VeryCoarseTimer, timeout=self._schritt)
        self.m.kerne()
        self._uhr.start(1000)

    # ---- Ereignisse ----
    def _upower(self, _art, neu, _weg):
        if "OnBattery" not in neu or bool(neu["OnBattery"]) == self.akku:
            return
        self.akku = bool(neu["OnBattery"])
        self.p.schreibe("Stromquelle: " + ("Akku" if self.akku else "Netz"))
        self._schonzeit, self._gesetzt = time.monotonic() + 5, None
        self.von_hand = False                   # neue Stromquelle: Automatik übernimmt wieder
        self.ent.zuruecksetzen()                # auf Akku sofort sparen, nicht erst nach 45 s
        self.melder.zuruecksetzen()
        self.m.vergiss_programme()
        self._akku_zeit = self._fresser_zeit = 0.0
        self._schritt()

    def _ppd(self, _art, neu, _weg):
        if "ActiveProfileHolds" in neu:
            self.halter = len(neu["ActiveProfileHolds"])
        if "ActiveProfile" not in neu:
            return
        self.profil = str(neu["ActiveProfile"])
        if self.profil == PROFIL[self._grundwert()] and self._gesetzt not in (None, self._grundwert()) and not self.von_hand:
            # PowerDevil stellt beim Profilwechsel (z. B. Akku schwach) seinen Grundwert her: übernehmen, nicht dagegenhalten
            self._gesetzt = None
            self.ent.zuruecksetzen()
            return
        if (self.e.betrieb == "Automatik" and not self.vergleich and self._gesetzt is not None and not self.halter
                and time.monotonic() > self._schonzeit and self.profil != PROFIL[self._gesetzt] and not self.von_hand):
            self.von_hand = True
            self.p.schreibe("Modus wurde von Hand geändert, Automatik pausiert (bis zum nächsten Wechsel Netz/Akku)")
            self.takt.emit()

    def _fensterwechsel(self, v):
        self._vorn_name = prozessname(v.pid) if v.pid else ""
        self._vorn_menge.add(self._vorn_name)
        if modell.ist_spiel(v.klasse, v.vollbild) or self._vorn_name in self.e.programme:
            QTimer.singleShot(300, self._schritt)   # gleich reagieren, nicht erst beim nächsten Takt

    # ---- Schalten ----
    def _merke_original(self):
        if not self.e.original and self.profil:
            self.e.original = self.profil
            self.e.speichern()

    def _setze(self, modus):
        ziel = PROFIL[modus]
        if ziel not in self.verfuegbar:
            ziel = "balanced"
        try:
            dbus.Interface(self.sys.get_object(*PPD[:2]), EIG).Set(PPD[2], "ActiveProfile", ziel)
            self.profil = ziel
            return True
        except dbus.DBusException as x:
            self.p.schreibe(f"Umschalten auf {NAME[modus]} fehlgeschlagen: {x.get_dbus_message()}")
            return False

    def _grundwert(self):
        return self.e.akku_ruhe if self.akku else self.e.netz_ruhe

    def original_herstellen(self):
        # zurück auf den Wert, den PowerDevil für diese Stromquelle vorgibt (nicht auf den beim Start gemerkten)
        if self.e.original and self.profil != PROFIL[self._grundwert()]:
            self._setze(self._grundwert())
        self.e.original = ""
        self.e.speichern()

    def wechsle_betrieb(self, b):
        self.beende_vergleich("Vergleich abgebrochen")
        if b == self.e.betrieb and not self.von_hand:
            return
        if self.e.betrieb == "Automatik" and b != "Automatik":
            self.original_herstellen()
        if b == "Aus":
            self.bildrate_zurueck()
        self.e.betrieb, self.von_hand, self._gesetzt, self._probe = b, False, None, None
        self.ent.zuruecksetzen()
        if b == "Automatik":
            self._merke_original()
        self.e.speichern()
        self.p.schreibe("Betrieb: " + ("Probebetrieb" if b == "Probe" else b))
        self._schritt()

    # ---- Takt ----
    def _schritt(self):
        try:
            self._miss_und_schalte()
        except Exception as x:                  # der Dienst soll an einem Messfehler nicht sterben
            self.grund = f"Fehler: {x}"
            self.p.schreibe(self.grund)
        wach = self.ent.wach or self.offen or self.vergleich or self.lage.kerne >= self._ab_mittel()
        ms = 1000 * (WACH if wach else RUHE_AKKU if self.akku else RUHE_NETZ)
        if self.e.betrieb == "Aus" and not self.offen:
            ms = 60000                          # nur noch auf Ereignisse warten
        if self._uhr.interval() != ms:
            self._uhr.start(ms)
        self.takt.emit()

    def _ab_mittel(self):
        return self.e.akku_kerne_mittel if self.akku else self.e.kerne_mittel

    def _miss_und_schalte(self):
        w = self.m.kerne()
        if w is None:
            return
        kerne, sek = w
        jetzt = time.monotonic()
        # Ohne CPU-Arbeit rechnet auch die Grafik nicht nennenswert: dann nicht wecken, alte Werte verwerfen
        prozent = -1.0 if self.m.hat_watt else 0.0
        if kerne > 0.15 or self.offen or self.ent.stufe or self.vergleich:
            prozent = self.m.grafik()
        else:
            self.m.chip_watt = self.m.gfx_watt = 0.0
        if any(m != SPAREN for m in self.e.programme.values()) and jetzt - self._laufend_zeit > 15:
            self._laufend, self._laufend_zeit = self.m.laufend(), jetzt
        v = self.vg
        l = self.lage = Lage(kerne, self.m.gfx_watt, self.m.chip_watt, self.akku, modell.ist_spiel(v.klasse, v.vollbild),
                             self._laufend, self._vorn_name, v.vollbild, prozent)
        self._akku(l, sek, jetzt)
        if self.vergleich:
            self._schritt_vergleich(l, sek)
            return
        if self.e.betrieb == "Aus":
            self.grund, self.ziel = "Automatik ist aus", self._profil_modus()
            return
        self._fresser(jetzt)
        self._bildrate(l, jetzt)

        ziel, grund = self.ent.entscheide(l, sek, min(sek, 1.2))
        if self.e.betrieb == "Probe":
            self.ziel, self.grund = ziel, grund
            if self._probe != ziel:
                self._probe = ziel
                self.p.schreibe(f"Probe: würde schalten auf {NAME[ziel]} – {self._werte(grund, l)}")
            return
        if self.von_hand:
            self.ziel, self.grund = self._profil_modus(), "von Hand gewählt"
            return
        if self.halter:                         # z. B. ein Spielstarter hält das Profil über PPD fest
            self.ziel, self.grund, self._gesetzt = self._profil_modus(), "Ein anderes Programm hält das Energieprofil fest", None
            return
        self.ziel, self.grund = ziel, grund
        if self.profil != PROFIL[ziel]:
            if jetzt < self._naechster:
                return
            self._schonzeit = max(self._schonzeit, jetzt + 3)
            if not self._setze(ziel):
                self._naechster = jetzt + 300
                return
            self.p.schreibe(f"{NAME[ziel]} – {self._werte(grund, l)}")
        self._gesetzt = ziel

    def _profil_modus(self):
        return PROFIL.index(self.profil) if self.profil in PROFIL else None

    def _werte(self, grund, l):
        chip = f", Chip {l.chip_watt:.0f} W" if l.chip_watt > 0 else ""
        return f"{grund} ({zahl(l.kerne)} Kerne, Grafik {l.grafik_text}{chip}, {'Akku' if l.akku else 'Netz'})"

    def _ruhig(self, l):
        return l.kerne < self.e.kerne_mittel and not l.grafik(self.e) and not l.spiel

    # ---- Akku und Stromfresser ----
    def _akku(self, l, sek, jetzt):
        if not l.akku:
            self.akku_info = None
            self.bilanz.netz()
            return
        takt = 1 if self.vergleich else 5 if self.offen else 30
        if jetzt - self._akku_zeit < takt - 0.5:
            return
        vergangen = min(jetzt - self._akku_zeit, 60) if self._akku_zeit else 0
        self._akku_zeit = jetzt
        self.akku_info = a = akkustand()
        if a and a[0] > 0 and vergangen and not self.vergleich:
            self.bilanz.nimm(a[0], a[2], self._ruhig(l), vergangen)

    def _fresser(self, jetzt):
        if not (self.e.fresser_melden and self.akku) or jetzt - self._fresser_zeit < 60:
            return
        erstes = self._fresser_zeit == 0
        self._fresser_zeit = jetzt
        je = self.m.programme()
        vorn, self._vorn_menge = self._vorn_menge | {self._vorn_name[:15]}, {self._vorn_name}
        if erstes or not je:
            return
        # /proc kürzt Programmnamen auf 15 Zeichen
        for name, kerne in self.melder.nimm(je, {v[:15] for v in vorn} | NIE, self.e.fresser_kerne):
            if name in self.e.nie_melden or self.m.nur_in(name, self.e.nie_melden_ordner):
                continue
            self.p.schreibe(f"Stromfresser: {name}, im Schnitt {zahl(kerne)} Kerne")
            if self.melde and not self.vg.vollbild:
                self.melde(name, kerne)

    # ---- Bildrate ----
    def _bildrate(self, l, jetzt):
        """Schaltet nur, wenn sich der Wunsch ändert und hält (runter 15 s, zurück 3 s)."""
        self._hz_spiel = modell.spiel_vorn(self._hz_spiel, self.e, l)
        wunsch = modell.weniger_hz(self.e, l, self._hz_spiel)
        if wunsch == bool(self.e.hz_normal) or (wunsch and self._hz_fehlt):
            self._hz_wunsch = None
            if not l.akku:
                self._hz_fehlt = False
            return
        if self._hz_wunsch != wunsch:
            self._hz_wunsch, self._hz_seit = wunsch, jetzt
            return
        if jetzt - self._hz_seit < (15 if wunsch else 3):
            return
        self._hz_wunsch = None
        if not wunsch:
            self.bildrate_zurueck()
            return
        s = Bildrate.intern()
        if not s:                               # Deckel zu: in einer Minute wieder nachsehen
            self._hz_wunsch, self._hz_seit = wunsch, jetzt + 45
            return
        ziel = Bildrate.finde(s["raten"], self.e.akku_hz, s["hz"])
        if ziel is None:
            self._hz_fehlt = True               # bis zum nächsten Wechsel ans Netz nicht wieder versuchen
            self.p.schreibe(f"Bildschirm bietet nichts zwischen {self.e.akku_hz} und {s['hz']:.0f} Hz, Bildrate bleibt")
            return
        self.e.hz_normal = s["hz"]
        self.e.speichern()
        if Bildrate.setze(s, ziel):
            self.p.schreibe(f"Bildschirm auf {ziel:.0f} Hz (Akku)")
        else:
            self._hz_fehlt = True
            self.p.schreibe(f"Bildschirm: {ziel:.0f} Hz nicht angenommen")
            self.bildrate_zurueck()

    def bildrate_zurueck(self):
        if not self.e.hz_normal:
            return True
        s = Bildrate.intern()
        if not s:
            return False                        # Deckel zu: beim nächsten Takt wieder versuchen
        hz = min(s["raten"], key=lambda h: abs(h - self.e.hz_normal))
        if abs(hz - s["hz"]) >= 1 and not Bildrate.setze(s, hz):
            self.p.schreibe("Bildschirm: normale Bildrate nicht wiederhergestellt")
            return False
        self.e.hz_normal = 0
        self.e.speichern()
        self.p.schreibe(f"Bildschirm wieder auf {hz:.0f} Hz")
        return True

    # ---- Vergleich ----
    def starte_vergleich(self):
        """None = gestartet, sonst der Grund, warum es nicht geht."""
        if self.vergleich:
            return None
        if not self.akku or not (self.akku_info and self.akku_info[0] > 0):
            return "Geht nur im Akkubetrieb: Zieh das Netzteil ab und versuch es nach ein paar Sekunden noch einmal."
        self.bildrate_zurueck()
        s = Bildrate.intern()
        if not s:
            return "Der Notebook-Bildschirm ist aus."
        niedrig = Bildrate.finde(s["raten"], self.e.akku_hz or 48, s["hz"])
        if niedrig is None:
            return "Der Bildschirm hat keine niedrigere Bildrate."
        self._v_schirm, self._v_hz, self._v_profil = s, (niedrig, s["hz"]), self.profil
        self.e.hz_normal = s["hz"]
        self.e.speichern()
        try:
            o = dbus.SessionBus().get_object("org.freedesktop.ScreenSaver", "/org/freedesktop/ScreenSaver")
            self._sperre = (o, o.Inhibit("Energie-Automatik", "Vergleichsmessung", dbus_interface="org.freedesktop.ScreenSaver"))
        except dbus.DBusException:
            self._sperre = None
        self.vergleich = Vergleich()
        self.p.schreibe("Vergleich gestartet")
        return None if self._abschnitt() else "Umschalten fehlgeschlagen."

    def _abschnitt(self):
        niedrig, modus = self.vergleich.jetzt
        if self._setze(modus) and Bildrate.setze(self._v_schirm, self._v_hz[0 if niedrig else 1]):
            return True
        self.beende_vergleich("Vergleich abgebrochen: Umschalten fehlgeschlagen")
        return False

    def _schritt_vergleich(self, l, sek):
        v = self.vergleich
        self.ziel, self.grund = v.jetzt[1], f"Vergleich läuft, noch {dauer(v.rest_sek / 3600)}"
        if not l.akku or not self.akku_info:
            self.beende_vergleich("Vergleich abgebrochen: kein Akkubetrieb")
            return
        if not v.nimm(self.akku_info[0], self._ruhig(l), sek):
            return
        if not v.fertig:
            self._abschnitt()
            return
        self.e.vergleich = {"am": time.strftime("%d.%m.%Y"), "hz_niedrig": self._v_hz[0], "hz_normal": self._v_hz[1],
                            "voll_wh": self.akku_info[2], "punkte": v.punkte}
        self.beende_vergleich("Vergleich fertig: " + modell.auswerten(self.e.vergleich).replace("\n", "; "))

    def beende_vergleich(self, grund):
        if not self.vergleich:
            return
        self.vergleich = None
        if self._sperre:
            try:
                self._sperre[0].UnInhibit(self._sperre[1], dbus_interface="org.freedesktop.ScreenSaver")
            except dbus.DBusException:
                pass
        self.bildrate_zurueck()
        if self._v_profil in PROFIL:
            self._setze(PROFIL.index(self._v_profil))
        self._gesetzt, self._schonzeit = None, time.monotonic() + 5
        self.melder.zuruecksetzen()
        self.e.speichern()
        self.p.schreibe(grund)

    def ende(self):
        self._uhr.stop()
        self.beende_vergleich("Vergleich abgebrochen")
        if self.e.betrieb == "Automatik":
            self.original_herstellen()
        self.bildrate_zurueck()
        self.bilanz.speichern()
        self.vg.entladen()
        self.p.schreibe("beendet")
