"""Messwerte aus /proc und /sys sowie Bildrate über kscreen-doctor.

Sparsam: Ein Takt liest nur /proc/stat. Die Grafik wird erst gefragt, wenn auch die CPU etwas tut, die Programmliste
nur einmal je Minute auf Akku, der Akku alle 30 s.
"""
import glob
import json
import os
import struct
import subprocess
import time

TAKT = os.sysconf("SC_CLK_TCK")
SEITE = "/sys/class/power_supply/"


def _lies(pfad, standard=None):
    try:
        with open(pfad) as f:
            return f.read().strip()
    except OSError:
        return standard


class Messung:
    def __init__(self):
        self._cpu = self._zeiten = None
        self._zeit = time.monotonic()
        self.gpu = next((g for g in sorted(glob.glob("/sys/class/drm/card*/device"))
                         if _lies(g + "/vendor") == "0x1002"), None)
        self.chip_watt = self.gfx_watt = 0.0
        self.hat_watt = self.gpu is not None and self._gpu_metrics() is not None

    # ---- CPU ----
    def kerne(self):
        """(ausgelastete Kerne im Schnitt seit dem letzten Aufruf, Sekunden) oder None beim ersten Mal/nach Standby."""
        with open("/proc/stat") as f:
            w = [int(x) for x in f.readline().split()[1:9]]
        beschaeftigt, jetzt = sum(w) - w[3] - w[4], time.monotonic()
        alt, vorher = self._cpu, self._zeit
        self._cpu, self._zeit = beschaeftigt, jetzt
        sek = jetzt - vorher
        if alt is None or sek < 0.2 or sek > 60:
            return None
        return max(0.0, (beschaeftigt - alt) / TAKT / sek), sek

    # ---- Grafik/Chip ----
    def _gpu_metrics(self):
        """(Chip-Watt, Grafik-Watt) aus gpu_metrics v3.0 (Strix Halo), sonst None.
        Aufbau: drivers/gpu/drm/amd/include/kgd_pp_interface.h, struct gpu_metrics_v3_0."""
        try:
            with open(self.gpu + "/gpu_metrics", "rb") as f:
                d = f.read()
        except OSError:
            return None
        if len(d) < 132 or (d[2], d[3]) != (3, 0):
            return None
        # Kopf 4, 19 Temperaturen, 2 + 8 + 16 Auslastungen, 4 Speicherwerte (je u16) = 102, aufgefüllt auf 104
        socket, _ipu, _apu, gfx = struct.unpack_from("<IH2xII", d, 112)
        if socket == 0xFFFFFFFF or gfx == 0xFFFFFFFF:
            return None
        return socket / 1000, gfx / 1000

    def grafik(self):
        """Liest Chip- und Grafikleistung; gibt die Auslastung in % zurück, wenn es keine Grafik-Watt gibt, sonst -1."""
        if not self.gpu:
            return 0.0
        w = self._gpu_metrics() if self.hat_watt else None
        if w:
            self.chip_watt, self.gfx_watt = w
            return -1.0
        for n in glob.glob(self.gpu + "/hwmon/hwmon*/power1_*"):
            if n.endswith(("average", "input")):
                self.chip_watt = int(_lies(n, "0") or 0) / 1e6
        return float(_lies(self.gpu + "/gpu_busy_percent", "0") or 0)

    # ---- Programme ----
    def programme(self):
        """{Programm: Kerne im Schnitt seit dem letzten Aufruf}. Teuer (alle Prozesse), daher selten aufrufen."""
        neu, jetzt = {}, time.monotonic()
        for p in os.listdir("/proc"):
            if not p.isdigit():
                continue
            s = _lies(f"/proc/{p}/stat")
            if not s:
                continue
            a, z = s.index("("), s.rindex(")")
            f = s[z + 2:].split()
            if f[1] in ("0", "2"):      # Kernel-Fäden
                continue
            neu[(p, f[19])] = (s[a + 1:z].lower(), int(f[11]) + int(f[12]))
        alt, self._zeiten = self._zeiten, (jetzt, neu)
        if alt is None or jetzt - alt[0] > 150:
            return {}
        je = {}
        for k, (name, t) in neu.items():
            je[name] = je.get(name, 0.0) + (t - alt[1].get(k, (name, 0))[1]) / TAKT / (jetzt - alt[0])
        return je

    def vergiss_programme(self):
        self._zeiten = None

    @staticmethod
    def laufend():
        return frozenset(filter(None, ((_lies(f"/proc/{p}/comm") or "").lower() for p in os.listdir("/proc") if p.isdigit())))

    @staticmethod
    def nur_in(name, ordner):
        """Läuft das Programm ausschließlich aus einem der Ordner?"""
        drin = fremd = False
        for p in os.listdir("/proc"):
            if p.isdigit() and (_lies(f"/proc/{p}/comm") or "").lower() == name:
                try:
                    pfad = os.readlink(f"/proc/{p}/exe")
                except OSError:
                    pfad = ""
                if any(pfad.startswith(o.rstrip("/") + "/") for o in ordner):
                    drin = True
                else:
                    fremd = True
        return drin and not fremd


def akkustand():
    """(Watt, Rest-Wh, Voll-Wh, Prozent), Watt = 0 solange der Akku nichts meldet; None ohne Akku."""
    for a in sorted(glob.glob(SEITE + "*")):
        if _lies(a + "/type") != "Battery" or _lies(a + "/scope") == "Device":
            continue
        z = lambda n: int(_lies(f"{a}/{n}", "0") or 0)
        volt = z("voltage_now") / 1e6
        watt = z("power_now") / 1e6 or z("current_now") / 1e6 * volt
        rest = z("energy_now") / 1e6 or z("charge_now") / 1e6 * volt
        voll = z("energy_full") / 1e6 or z("charge_full") / 1e6 * volt
        if _lies(a + "/status") != "Discharging":
            watt = 0.0
        return abs(watt), rest, voll, z("capacity")
    return None


class Bildrate:
    """Nur der eingebaute Bildschirm. KWin merkt sich die Rate, deshalb hält einstellungen.json fest, wohin zurück."""

    @staticmethod
    def _aus():
        try:
            r = subprocess.run(["kscreen-doctor", "-j"], capture_output=True, text=True, timeout=10)
            t = r.stdout
            return json.loads(t[t.index("{"):])["outputs"]
        except (OSError, ValueError, KeyError, subprocess.SubprocessError):
            return []

    @classmethod
    def intern(cls):
        """{name, hz, raten: {hz: modus-id}} des aktiven Notebook-Bildschirms in der jetzigen Auflösung, sonst None."""
        for o in cls._aus():
            if not (o.get("enabled") and o.get("connected") and str(o.get("name", "")).startswith(("eDP", "LVDS", "DSI"))):
                continue
            modi = {str(m["id"]): m for m in o["modes"]}
            j = modi.get(str(o.get("currentModeId")))
            if not j:
                return None
            raten = {}
            for i, m in modi.items():
                if m["size"] == j["size"]:
                    raten.setdefault(round(m["refreshRate"], 2), i)
            return {"name": o["name"], "hz": round(j["refreshRate"], 2), "raten": raten}
        return None

    @staticmethod
    def finde(raten, wunsch, unter=1e9):
        """Rate, die dem Wunsch entspricht, sonst die kleinste zwischen Wunsch und „unter“; None wenn es keine gibt."""
        gut = sorted(h for h in raten if h >= wunsch - 1 and h < unter - 1)
        return gut[0] if gut else None

    @classmethod
    def setze(cls, schirm, hz):
        try:
            subprocess.run(["kscreen-doctor", f"output.{schirm['name']}.mode.{schirm['raten'][hz]}"],
                           capture_output=True, timeout=15)
        except (OSError, KeyError, subprocess.SubprocessError):
            return False
        neu = cls.intern()
        return neu is not None and abs(neu["hz"] - hz) < 1
