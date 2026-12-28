"""Einstellungen und reine Entscheidungslogik, ohne Zugriff auf das System (dadurch prüfbar: selbsttest.py)."""
import json
import math
import statistics
from dataclasses import asdict, dataclass, field, fields

from plasma import speichere_json

SPAREN, MITTEL, LEISTUNG = 0, 1, 2
PROFIL = ["power-saver", "balanced", "performance"]
NAME = ["Beste Energieeffizienz", "Ausbalanciert", "Beste Leistung"]


def zahl(w, stellen=1):
    return f"{w:.{stellen}f}".replace(".", ",")


@dataclass
class Einstellungen:
    betrieb: str = "Automatik"          # Automatik, Probe, Aus
    netz_ruhe: int = LEISTUNG           # wie [AC] in powerdevilrc: am Netz regelt allein PowerDevil
    netz_max: int = LEISTUNG
    akku_ruhe: int = SPAREN
    akku_max: int = MITTEL              # Volle Leistung kostet unterwegs 14 % mehr Strom für 5 % mehr Tempo
    kerne_mittel: float = 1.0           # ausgelastete Kerne, ab denen am Netz hochgeschaltet wird
    kerne_leistung: float = 4.0
    akku_kerne_mittel: float = 2.0      # auf Akku später hoch ...
    gpu_watt: int = 12
    gpu_prozent: int = 40               # nur, wenn der Treiber keine Grafik-Watt meldet
    hoch_sek: int = 3
    runter_sek: int = 45
    akku_runter_sek: int = 15           # ... und schneller wieder runter
    spiele_erkennen: bool = True
    akku_hz: int = 48                   # gewünschte Bildrate des Notebook-Bildschirms auf Akku, 0 = nicht ändern
    hz_normal: float = 0                # gesenkt: hierhin zurück (übersteht einen Absturz)
    fresser_melden: bool = True
    fresser_kerne: float = 0.3
    nie_melden: list = field(default_factory=list)
    nie_melden_ordner: list = field(default_factory=lambda: [])
    programme: dict = field(default_factory=dict)   # Programmname -> Modus
    original: str = ""                  # Profil vor dem ersten Eingriff
    vergleich: dict = field(default_factory=dict)

    @classmethod
    def laden(cls, datei, melde=print):
        e = cls()
        try:
            roh = json.loads(datei.read_text(encoding="utf-8"))
            for f in fields(cls):
                if f.name in roh:
                    setattr(e, f.name, roh[f.name])
        except FileNotFoundError:
            pass
        except (OSError, ValueError, AttributeError) as x:
            melde(f"Einstellungen nicht lesbar, nehme Standard: {x}")
            e = cls()
        e._datei = datei
        return e

    def speichern(self):
        speichere_json(self._datei, asdict(self))


@dataclass
class Lage:
    """Messwerte eines Takts."""
    kerne: float = 0.0
    gpu_watt: float = 0.0
    chip_watt: float = 0.0
    akku: bool = False
    spiel: bool = False
    laufend: frozenset = frozenset()
    vorn: str = ""
    vollbild: bool = False
    gpu_prozent: float = -1.0           # >= 0: kein Wattzähler, Auslastung nehmen

    def grafik(self, e, anteil=1.0):
        if self.gpu_prozent >= 0:
            return self.gpu_prozent >= e.gpu_prozent * anteil
        return self.gpu_watt >= e.gpu_watt * anteil

    @property
    def grafik_text(self):
        return f"{self.gpu_prozent:.0f} %" if self.gpu_prozent >= 0 else f"{self.gpu_watt:.0f} W"


def ist_spiel(klasse, vollbild):
    """Vollbildfenster aus Steam/Proton, Wine oder gamescope gelten sofort als Spiel, der Rest über die Grafiklast."""
    k = klasse.lower()
    return vollbild and (k.startswith("steam_app_") or k.endswith(".exe") or k == "gamescope")


def spiel_vorn(bisher, e, l):
    """Anderes Spiel: füllt den Bildschirm und lastet die Grafik aus. Gilt weiter (Menü, Ladebild), solange es vorn bleibt."""
    if l.vollbild and l.grafik(e):
        return l.vorn
    return bisher if bisher == l.vorn else ""


def weniger_hz(e, l, spiel=""):
    """Niedrige Bildrate: nur auf Akku, nicht im Spiel und nicht, wenn ein Programm mit „Beste Leistung“ vorn ist."""
    return (spiel == "" and e.betrieb != "Aus" and e.akku_hz > 0 and l.akku and not l.spiel
            and e.programme.get(l.vorn) != LEISTUNG)


class Entscheider:
    def __init__(self, e):
        self.e = e
        self.zuruecksetzen()

    def zuruecksetzen(self):
        self._ab1 = self._ab2 = self._ruhig = 0.0
        self.stufe = 0

    @property
    def wach(self):
        """Muss genauer hingesehen werden (Last da oder gerade vorbei)?"""
        return self.stufe > 0 or self._ab1 > 0

    def entscheide(self, l, sek, sek_hoch=None):
        """(Modus, Grund). sek_hoch: so viel zählt der Takt beim Hochschalten – nach einem langen Leerlauf-Takt
        nur 1 s, sonst würde ein kurzer Ausschlag darin schon reichen."""
        e, hoch = self.e, sek if sek_hoch is None else sek_hoch
        ab_mittel = e.akku_kerne_mittel if l.akku else e.kerne_mittel
        ab_leistung = max(e.kerne_leistung, ab_mittel)
        runter = e.akku_runter_sek if l.akku else e.runter_sek
        # zum Halten genügen 60 % der Schwelle
        h1, h2 = (0.6 if self.stufe >= 1 else 1), (0.6 if self.stufe >= 2 else 1)
        gpu = l.grafik(e, h2)
        roh = 2 if l.kerne >= ab_leistung * h2 or gpu else 1 if l.kerne >= ab_mittel * h1 else 0
        self._ab1 = self._ab1 + hoch if roh >= 1 else 0
        self._ab2 = self._ab2 + hoch if roh >= 2 else 0
        if self._ab2 >= e.hoch_sek:
            self.stufe = 2
        elif self._ab1 >= e.hoch_sek and self.stufe < 1:
            self.stufe = 1
        self._ruhig = self._ruhig + sek if roh < self.stufe else 0
        if self._ruhig >= runter:
            self.stufe, self._ruhig = roh, 0

        ruhe, oben = (e.akku_ruhe, e.akku_max) if l.akku else (e.netz_ruhe, e.netz_max)
        oben = max(ruhe, oben)
        ziel = self.stufe
        grund = ("Ruhe" if self.stufe == 0 else "Last vorbei, warte noch" if self._ruhig > 0
                 else "Grafik rechnet" if gpu else "CPU rechnet")
        sparsam = e.programme.get(l.vorn) == SPAREN
        if sparsam:
            ziel, grund = 0, f"{l.vorn} (immer sparsam)"
        elif e.spiele_erkennen and l.spiel:
            ziel, grund = 2, "Spiel im Vollbild"
        regeln = [(m, n) for n, m in e.programme.items() if m != SPAREN and n in l.laufend]
        if regeln:
            m, n = max(regeln)
            if m >= ziel:
                ziel, grund = m, f"{n} läuft"
        return min(max(ziel, ruhe), oben), grund


class Melder:
    """Findet Programme, die im Hintergrund minutenlang rechnen. Reine Logik, beendet nichts."""
    MINUTEN = 5

    def __init__(self):
        self._s = {}

    def zuruecksetzen(self):
        for s in self._s.values():
            s.update(lang=0, summe=0.0)

    def nimm(self, kerne, vorn, grenze, sek=60):
        """Einmal je Minute: kerne = {Programm: Kerne im Schnitt}, vorn = alles, was in der Minute vorn war.
        Meldet ein Programm einmal je Vorfall und frühestens nach einer Stunde erneut."""
        neu = []
        for n in set(self._s) | set(kerne):
            k = kerne.get(n, 0.0)
            s = self._s.setdefault(n, {"lang": 0, "summe": 0.0, "gemeldet": False, "sperre": 0.0})
            s["sperre"] = max(0.0, s["sperre"] - sek)
            if k < grenze or n in vorn:
                s.update(lang=0, summe=0.0, gemeldet=False)
                if s["sperre"] <= 0:
                    del self._s[n]
                continue
            s["lang"] += 1
            s["summe"] += k
            if s["lang"] >= self.MINUTEN and not s["gemeldet"] and s["sperre"] <= 0:
                s.update(gemeldet=True, sperre=3600.0)
                neu.append((n, s["summe"] / s["lang"]))
        return neu


def dauer(stunden):
    m = round(min(max(stunden, 0), 99) * 60)
    return f"{m} Min." if m < 60 else f"{m // 60} Std. {m % 60} Min."


class Bilanz:
    """Durchschnittsverbrauch des ganzen Notebooks in Ruhe und unter Last über die letzten Stunden auf Akku."""

    def __init__(self, datei):
        self._datei, self._seit, self.jetzt = datei, 0.0, 0.0
        self.d = {"ruhe_sek": 0.0, "ruhe_ws": 0.0, "last_sek": 0.0, "last_ws": 0.0, "voll_wh": 0.0}
        try:
            self.d.update(json.loads(datei.read_text(encoding="utf-8")))
        except (OSError, ValueError):
            pass

    def speichern(self):
        self._seit = 0.0
        speichere_json(self._datei, self.d)

    def netz(self):
        if self.jetzt > 0:
            self.speichern()
        self.jetzt = 0.0

    def nimm(self, watt, voll_wh, ruhe, sek):
        self.jetzt = watt if self.jetzt <= 0 else self.jetzt + (watt - self.jetzt) * min(1, sek / 60)
        self.d["voll_wh"] = voll_wh
        a = "ruhe" if ruhe else "last"
        self.d[a + "_sek"] += sek
        self.d[a + "_ws"] += watt * sek
        if self.d[a + "_sek"] > 36000:
            self.d[a + "_sek"] /= 2
            self.d[a + "_ws"] /= 2
        self._seit += sek
        if self._seit >= 600:
            self.speichern()

    def schnitt(self, ruhe):
        a = "ruhe" if ruhe else "last"
        s, w = self.d[a + "_sek"], self.d[a + "_ws"]
        if s < 120 or w <= 0:
            return "noch zu wenig Messzeit"
        return f"{zahl(w / s)} W, voller Akku reicht {dauer(self.d['voll_wh'] / (w / s))}"


class Vergleich:
    """Bildrate niedrig/normal × Effizienz/Beste Leistung, drei Runden, jede zweite rückwärts, damit sich langsame
    Drift aufhebt. Zusammen 9 Minuten."""
    RUNDEN, ABSCHNITT, EINSCHWING = 3, 45, 20
    FOLGE = [(True, SPAREN), (False, SPAREN), (False, LEISTUNG), (True, LEISTUNG)]

    def __init__(self):
        self.nr, self._zeit, self._werte, self.punkte = 0, 0.0, [], []

    @property
    def fertig(self):
        return self.nr >= self.RUNDEN * 4

    @property
    def jetzt(self):
        i = self.nr % 4
        return self.FOLGE[i if self.nr // 4 % 2 == 0 else 3 - i]

    @property
    def rest_sek(self):
        return (self.RUNDEN * 4 - self.nr) * self.ABSCHNITT - self._zeit

    def nimm(self, watt, ruhig, sek):
        """True, wenn der nächste Abschnitt beginnt. Unruhige Sekunden zählen nicht mit."""
        self._zeit += sek
        if self._zeit > self.EINSCHWING and ruhig:
            self._werte.append(watt)
        if self._zeit < self.ABSCHNITT:
            return False
        if len(self._werte) >= max(1, (self.ABSCHNITT - self.EINSCHWING) / 4):
            niedrig, modus = self.jetzt
            self.punkte.append([self.nr // 4, niedrig, modus, statistics.median(self._werte)])
        self._werte, self._zeit = [], 0.0
        self.nr += 1
        return True


def auswerten(v):
    """Text zum Vergleich {punkte, hz_niedrig, hz_normal, voll_wh}. Meldet nur, wenn die Runden sich einig sind."""
    p, hz, modus = v["punkte"], [], []
    for r in sorted({x[0] for x in p}):
        g = [x for x in p if x[0] == r]
        if len(g) != 4:
            continue
        m = lambda i, w: statistics.mean(x[3] for x in g if x[i] == w)
        hz.append(m(1, False) - m(1, True))
        modus.append(m(2, LEISTUNG) - m(2, SPAREN))
    if len(hz) < 2:
        return "Zu unruhig zum Vergleichen: Im Hintergrund lief zu viel."
    grund = statistics.mean(x[3] for x in p)

    def satz(was, d):
        m = statistics.mean(d)
        einig = all(math.copysign(1, x) == math.copysign(1, m) for x in d) and max(d) - min(d) <= abs(m)
        if abs(m) < 0.2 or not einig:
            return f"{was}: kein klarer Unterschied ({zahl(min(d))} bis {zahl(max(d))} W)"
        plus = v["voll_wh"] / (grund - abs(m) / 2) - v["voll_wh"] / (grund + abs(m) / 2)
        return f"{was}: {'spart' if m > 0 else 'kostet'} {zahl(abs(m))} W, voller Akku in Ruhe {'+' if m > 0 else '−'}{dauer(plus)}"

    return (satz(f"{v['hz_niedrig']:.0f} statt {v['hz_normal']:.0f} Hz", hz) + "\n"
            + satz("Effizienz statt Beste Leistung", modus))
