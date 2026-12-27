using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace EnergieAutomatik;

/// <summary>Energiemodus lesen und setzen (nur der Modus, nie der Energieplan).</summary>
public static class Energie
{
	[DllImport("powrprof.dll")] private static extern uint PowerSetActiveOverlayScheme(Guid g);
	[DllImport("powrprof.dll")] private static extern uint PowerGetActualOverlayScheme(out Guid g);
	[DllImport("powrprof.dll")] private static extern uint PowerGetUserConfiguredACPowerMode(out Guid g);
	[DllImport("powrprof.dll")] private static extern uint PowerGetUserConfiguredDCPowerMode(out Guid g);
	[DllImport("powrprof.dll")] private static extern uint PowerSetUserConfiguredACPowerMode(ref Guid g);
	[DllImport("powrprof.dll")] private static extern uint PowerSetUserConfiguredDCPowerMode(ref Guid g);
	[StructLayout(LayoutKind.Sequential)] private struct SPS { public byte Ac, Akku, Prozent, Sparmodus; public int Rest, Voll; }
	[DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SPS s);

	/// <summary>Nur zum Testen (--als-akku): tut so, als wäre das Netzteil ab.</summary>
	public static bool AlsAkku;
	public static bool Setze(Modus m) => PowerSetActiveOverlayScheme(Modi.Kennung[(int)m]) == 0;
	public static Guid? Jetzt() => PowerGetActualOverlayScheme(out Guid g) == 0 ? g : null;
	public static Guid? Netz() => PowerGetUserConfiguredACPowerMode(out Guid g) == 0 ? g : null;
	public static Guid? Akku() => PowerGetUserConfiguredDCPowerMode(out Guid g) == 0 ? g : null;
	public static bool SetzeNetz(Guid g) => PowerSetUserConfiguredACPowerMode(ref g) == 0;
	public static bool SetzeAkku(Guid g) => PowerSetUserConfiguredDCPowerMode(ref g) == 0;
	public static (bool Akku, bool Sparmodus, int Prozent) Quelle() => GetSystemPowerStatus(out SPS s) ? (s.Ac == 0 || AlsAkku, s.Sparmodus == 1, s.Prozent) : (false, false, 0);
}

/// <summary>CPU-Zeiten aller Prozesse in einem Aufruf (ohne Adminrechte) und die Wattzähler von Windows.</summary>
public sealed unsafe class Messung : IDisposable
{
	[DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int art, byte* p, int n, out int noetig);
	[DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string? q, nint u, out nint h);
	[DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(nint q, string pfad, nint u, out nint c);
	[DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(nint q);
	[DllImport("pdh.dll")] private static extern uint PdhCloseQuery(nint q);
	[StructLayout(LayoutKind.Explicit)] private struct WERT { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Zahl; }
	[DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterValue(nint c, uint f, nint art, out WERT w);
	[DllImport("user32.dll")] private static extern nint GetForegroundWindow();
	[DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint h, out uint pid);
	[DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int s);

	private byte[] _puffer = new byte[1 << 20];
	private Dictionary<long, long> _alt = new(), _neu = new();
	private readonly Dictionary<long, string> _namen = new();
	private long _zeit;
	private readonly nint _q, _chip, _gpu;
	/// <summary>Wattzähler für den ganzen Chip vorhanden (AMD „Socket Power“, Intel „RAPL_Package0_PKG“).</summary>
	public bool WattVorhanden { get; }
	/// <summary>Grafiklast in Prozent statt in Watt: kein Wattzähler für die Grafik oder mehrere Grafikkarten (der Zähler kennt nur die eingebaute).</summary>
	public bool GrafikProzent { get; }
	/// <summary>Nur zum Testen (--gpu-prozent).</summary>
	public static bool ErzwingeProzent;
	private readonly nint _last;
	[DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterArrayW(nint c, uint f, ref uint n, out uint zahl, byte* p);
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct DD { public int Size; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text; public uint Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key; }
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplayDevicesW(string? g, uint i, ref DD d, uint f);

	public double Sekunden { get; private set; }
	public double DwmKern { get; private set; }
	/// <summary>Belegte Kerne je Programmname im letzten Takt.</summary>
	public Dictionary<string, double> Je { get; } = new();

	public Messung()
	{
		if (PdhOpenQueryW(null, 0, out _q) != 0) { _q = 0; return; }
		// Ein Zähler lässt sich oft auch dann anlegen, wenn es ihn nicht gibt; erst zwei Messungen zeigen, ob er Werte liefert.
		nint Zaehler(string pfad) => PdhAddEnglishCounterW(_q, pfad, 0, out nint c) == 0 ? c : 0;
		nint amd = Zaehler(@"\Energy Meter(Socket Power)\Power"), intel = Zaehler(@"\Energy Meter(RAPL_Package0_PKG)\Power"), gpu = Zaehler(@"\Energy Meter(GPU Power)\Power");
		PdhCollectQueryData(_q); Thread.Sleep(250); PdhCollectQueryData(_q);
		_chip = Lebt(amd) ? amd : Lebt(intel) ? intel : 0; WattVorhanden = _chip != 0;
		GrafikProzent = ErzwingeProzent || !Lebt(gpu) || Grafikkarten() > 1;
		if (GrafikProzent) { _last = Zaehler(@"\GPU Engine(*)\Utilization Percentage"); PdhCollectQueryData(_q); } else _gpu = gpu;
	}

	private static bool Lebt(nint c) => c != 0 && PdhGetFormattedCounterValue(c, 0x200, 0, out WERT w) == 0 && w.Status <= 1;

	private static int Grafikkarten()
	{
		HashSet<string> k = new(); DD d = new() { Size = Marshal.SizeOf<DD>() };
		for (uint i = 0; EnumDisplayDevicesW(null, i, ref d, 0); i++) if (d.Id.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase)) k.Add(d.Id);
		return k.Count;
	}

	private byte[] _lastPuffer = new byte[1 << 17];
	/// <summary>Am stärksten belegte 3D- oder Recheneinheit, über alle Programme zusammengezählt (wie im Task-Manager). Videodekodierung zählt nicht.</summary>
	private double Grafiklast()
	{
		if (_last == 0) return 0;
		for (int versuch = 0; versuch < 3; versuch++)
			fixed (byte* p = _lastPuffer)
			{
				uint n = (uint)_lastPuffer.Length, r = PdhGetFormattedCounterArrayW(_last, 0x200, ref n, out uint zahl, p);
				if (r == 0x800007D2) { _lastPuffer = new byte[n + 16384]; continue; }
				if (r != 0) return 0;
				Dictionary<string, double> je = new(); double max = 0;
				for (int i = 0; i < zahl; i++)
				{
					byte* e = p + i * 24; if (*(uint*)(e + 8) > 1) continue;
					double w = *(double*)(e + 16); if (w <= 0) continue;
					string s = new(*(char**)e); int l = s.IndexOf("luid_", StringComparison.Ordinal);
					if (l < 0 || !(s.Contains("engtype_3D") || s.Contains("engtype_Compute"))) continue;
					s = s[l..]; max = Math.Max(max, je[s] = je.GetValueOrDefault(s) + w);
				}
				return Math.Min(100, max);
			}
		return 0;
	}

	/// <summary>null beim ersten Aufruf und nach einer langen Pause (Standby), weil dann der Vergleichswert fehlt.</summary>
	public Lage? Miss(Func<string, bool> uebergehen)
	{
		int n;
		while (true)
		{
			int r; fixed (byte* p = _puffer) r = NtQuerySystemInformation(5, p, _puffer.Length, out n);
			if (r == 0) break;
			if (r != unchecked((int)0xC0000004)) return null;
			_puffer = new byte[n + 65536];
		}
		long jetzt = Environment.TickCount64; double sek = (jetzt - _zeit) / 1000.0; bool erster = _zeit == 0 || sek > 10; _zeit = jetzt;
		HashSet<string> laufend = new(); double kerne = 0, dwm = 0; string vorn = "";
		GetWindowThreadProcessId(GetForegroundWindow(), out uint vornPid);
		_neu.Clear(); Je.Clear();
		fixed (byte* p = _puffer)
		{
			byte* e = p;
			while (true)
			{
				long pid = *(long*)(e + 80), zeit = *(long*)(e + 40) + *(long*)(e + 48), start = *(long*)(e + 32);
				if (pid != 0)
				{
					long schl = pid ^ (start << 20);
					if (!_namen.TryGetValue(schl, out string? name))
					{
						char* s = *(char**)(e + 64); name = s == null ? "" : new string(s, 0, *(ushort*)(e + 56) / 2).ToLowerInvariant();
						if (name.EndsWith(".exe")) name = name[..^4];
						if (_namen.Count > 4000) _namen.Clear();
						_namen[schl] = name;
					}
					laufend.Add(name); _neu[schl] = zeit;
					if (pid == vornPid) vorn = name;
					if (_alt.TryGetValue(schl, out long a))
					{
						double k = (zeit - a) / 1e7;
						if (k > 0 && sek > 0) Je[name] = Je.GetValueOrDefault(name) + k / sek;
						if (name == "dwm") dwm += k; else if (!uebergehen(name)) kerne += k;
					}
				}
				uint w = *(uint*)e; if (w == 0) break; e += w;
			}
		}
		(_alt, _neu) = (_neu, _alt);
		double chip = 0, gpu = 0;
		double last = GrafikProzent ? 0 : -1;
		if (_q != 0 && PdhCollectQueryData(_q) == 0) { if (_chip != 0) chip = Watt(_chip); if (_gpu != 0) gpu = Watt(_gpu); if (GrafikProzent) last = Grafiklast(); }
		if (erster || sek <= 0) { Sekunden = 0; return null; }
		Sekunden = sek; DwmKern = dwm / sek;
		bool ok = SHQueryUserNotificationState(out int zustand) == 0, spiel = ok && zustand == 3; // exklusives D3D-Vollbild
		return new Lage(kerne / sek, gpu, chip, Energie.Quelle().Akku, spiel, laufend, vorn, spiel || Fuellt(GetForegroundWindow()), last);
	}

	[StructLayout(LayoutKind.Sequential)] private struct RECT { public int L, T, R, B; }
	[StructLayout(LayoutKind.Sequential)] private struct MONI { public int Size; public RECT Ganz, Arbeit; public uint Flags; }
	[DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out RECT r);
	[DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint h, uint f);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(nint m, ref MONI i);
	[DllImport("user32.dll")] private static extern int GetWindowLongW(nint h, int n);

	/// <summary>Füllt das Fenster selbst randlos den Bildschirm? Der Vollbildzustand von Windows taugt dafür nicht: Den löst jedes bildschirmfüllende Fenster aus, auch im Hintergrund.</summary>
	private static bool Fuellt(nint h)
	{
		MONI m = new() { Size = Marshal.SizeOf<MONI>() };
		return h != 0 && (GetWindowLongW(h, -16) & 0xC00000) != 0xC00000 && GetWindowRect(h, out RECT r) && GetMonitorInfoW(MonitorFromWindow(h, 2), ref m)
			&& r.L <= m.Ganz.L && r.T <= m.Ganz.T && r.R >= m.Ganz.R && r.B >= m.Ganz.B;
	}

	private static double Watt(nint c) => PdhGetFormattedCounterValue(c, 0x200, 0, out WERT w) == 0 ? w.Zahl / 1000 : 0;
	public void Dispose() { if (_q != 0) PdhCloseQuery(_q); }
}

/// <summary>Bildrate: im Akkubetrieb senken; kurzer Wechsel löst den festhängenden Fenstermanager.</summary>
public static class Bildrate
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DM
	{
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public ushort SpecV, DrvV, Size, Extra; public uint Fields; public int X, Y; public uint Orient, FixedOut;
		public short Color, Duplex, YRes, TT, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public ushort LogPix; public uint Bpp, W, H, Flags, Hz, A, B, C, D, E, F, G, I;
	}
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string d, int m, ref DM dm);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string d, ref DM dm, nint h, uint f, nint l);

	[DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint f, out uint p, out uint m);
	[DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint f, ref uint p, byte[] pfade, ref uint m, byte[] modi, nint t);
	[DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(byte[] b);

	/// <summary>Gerätename des eingebauten Bildschirms, null wenn er aus ist (Deckel zu, nur externer Monitor).</summary>
	public static string? Intern()
	{
		if (GetDisplayConfigBufferSizes(2, out uint p, out uint m) != 0) return null;
		byte[] pf = new byte[72 * p], mo = new byte[64 * m];
		if (QueryDisplayConfig(2, ref p, pf, ref m, mo, 0) != 0) return null;
		for (int i = 0; i < p; i++)
		{
			uint art = BitConverter.ToUInt32(pf, 72 * i + 36);
			if (art != 0x80000000 && art != 11 && art != 6) continue; // intern, eDP, LVDS
			byte[] b = new byte[84]; BitConverter.GetBytes(1).CopyTo(b, 0); BitConverter.GetBytes(84).CopyTo(b, 4); Array.Copy(pf, 72 * i, b, 8, 12);
			if (DisplayConfigGetDeviceInfo(b) == 0) return System.Text.Encoding.Unicode.GetString(b, 20, 64).TrimEnd('\0');
		}
		return null;
	}

	private static uint Lies(string geraet, int nr) { DM d = new() { Size = (ushort)Marshal.SizeOf<DM>() }; return EnumDisplaySettingsW(geraet, nr, ref d) ? d.Hz : 0; }
	public static int Jetzt(string geraet) => (int)Lies(geraet, -1);
	/// <summary>In Windows eingestellte Rate; das Senken wird nie gespeichert, deshalb bleibt sie der Rückweg.</summary>
	public static int Normal(string geraet) => (int)Lies(geraet, -2);

	/// <summary>Kleinste Rate, die Windows für diesen Bildschirm bei der aktuellen Auflösung anbietet; 0, wenn keine unter der eingestellten liegt.</summary>
	public static int Niedrigste(string geraet) { int n = Normal(geraet); foreach (int h in Raten(geraet)) if (h > 1 && h < n) return h; return 0; }

	public static SortedSet<int> Raten(string geraet)
	{
		SortedSet<int> r = new(); DM j = new() { Size = (ushort)Marshal.SizeOf<DM>() }, d = new() { Size = (ushort)Marshal.SizeOf<DM>() };
		if (EnumDisplaySettingsW(geraet, -1, ref j)) for (int i = 0; EnumDisplaySettingsW(geraet, i, ref d); i++) if (d.W == j.W && d.H == j.H && d.Bpp == j.Bpp && (d.Flags & 2) == 0) r.Add((int)d.Hz); // ohne Zeilensprung
		return r;
	}

	/// <summary>Nur für die laufende Sitzung, nichts wird dauerhaft gespeichert.</summary>
	public static bool Setze(string geraet, int hz)
	{
		DM d = new() { Size = (ushort)Marshal.SizeOf<DM>() }; if (!EnumDisplaySettingsW(geraet, -1, ref d)) return false;
		if (d.Hz == hz) return true;
		d.Hz = (uint)hz; d.Fields = 0x400000; return ChangeDisplaySettingsExW(geraet, ref d, 0, 0, 0) == 0 && Jetzt(geraet) == hz;
	}

	public static string Wechsle(string geraet)
	{
		DM jetzt = new() { Size = (ushort)Marshal.SizeOf<DM>() };
		if (!EnumDisplaySettingsW(geraet, -1, ref jetzt)) return T("Bildschirm nicht lesbar");
		uint andere = 0; DM d = new() { Size = jetzt.Size };
		for (int i = 0; EnumDisplaySettingsW(geraet, i, ref d); i++)
			if (d.W == jetzt.W && d.H == jetzt.H && d.Bpp == jetzt.Bpp && d.Hz != jetzt.Hz && (andere == 0 || Math.Abs((int)d.Hz - 60) < Math.Abs((int)andere - 60))) andere = d.Hz;
		if (andere == 0) return T("keine zweite Bildrate vorhanden");
		DM kurz = jetzt; kurz.Hz = andere; kurz.Fields = 0x400000;
		int r1 = ChangeDisplaySettingsExW(geraet, ref kurz, 0, 0, 0), r2 = 0;
		Thread.Sleep(2000);
		jetzt.Fields = 0x400000;
		for (int i = 0; i < 3 && (r2 = ChangeDisplaySettingsExW(geraet, ref jetzt, 0, 0, 0)) != 0; i++) Thread.Sleep(1000);
		return $"{jetzt.Hz} → {andere} → {jetzt.Hz} Hz" + (r1 == 0 && r2 == 0 ? "" : T(" (Fehler {0}/{1})", r1, r2));
	}
}
