using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace EnergieAutomatik;

internal static class Programm
{
	/// <summary>Schalter: --selbsttest &lt;Datei&gt;, --bild &lt;PNG&gt; (Fenster abbilden), --daten &lt;Ordner&gt;, --fenster, --beenden, --als-akku (Test: Akkubetrieb vortäuschen, Verbrauch erfunden; dazu --schnell), --gpu-prozent (Test: Grafiklast statt Watt), --bildratentest &lt;Datei&gt; (schaltet kurz um), --sprache auto|de|en, --sprachtest &lt;Quellordner&gt; &lt;Datei&gt;</summary>
	[STAThread]
	private static int Main(string[] a)
	{
		string? Wert(string s) { int i = Array.IndexOf(a, s); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
		if (Wert("--daten") is string d) Einstellungen.Ordner = d;
		if (Wert("--sprache") is string sp) { Sprachen.Erzwungen = sp; Sprachen.Waehle(sp); }
		if (Array.IndexOf(a, "--sprachtest") is int st && st >= 0 && st + 2 < a.Length) return Sprachen.Pruefe(a[st + 1], a[st + 2]);
		Energie.AlsAkku = a.Contains("--als-akku");
		Messung.ErzwingeProzent = a.Contains("--gpu-prozent");
		if (Energie.AlsAkku && a.Contains("--schnell")) { Melder.MinuteSek = 3; Vergleich.AbschnittSek = 4; Vergleich.EinschwingSek = 1; }
		if (Wert("--selbsttest") is string t) return Selbsttest.Lauf(t);
		if (Wert("--bildratentest") is string h) return Selbsttest.Bildraten(h);
		ApplicationConfiguration.Initialize();
		if (Wert("--bildmeldung") is string bm)
		{
			System.Windows.Window w = Meldung.Baue(T("Beispielprogramm (beispiel)"), 0.5, () => { }); w.Show(); w.UpdateLayout();
			System.Windows.FrameworkElement k = (System.Windows.FrameworkElement)w.Content;
			System.Windows.Media.Imaging.RenderTargetBitmap b = new((int)k.ActualWidth + 36, (int)k.ActualHeight + 32, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); b.Render(w);
			System.Windows.Media.Imaging.PngBitmapEncoder e = new(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using FileStream o = File.Create(bm); e.Save(o); w.Close(); return 0;
		}
		if (Wert("--bild") is string bild) return Bild(bild);
		using Mutex einmal = new(false, @"Local\Energie-Automatik");
		using EventWaitHandle zeigen = new(false, EventResetMode.AutoReset, @"Local\Energie-Automatik-Zeigen"), ende = new(false, EventResetMode.AutoReset, @"Local\Energie-Automatik-Ende");
		bool erster; try { erster = einmal.WaitOne(0); } catch (AbandonedMutexException) { erster = true; }
		if (!erster) { (a.Contains("--beenden") ? ende : zeigen).Set(); return 0; }
		if (a.Contains("--beenden")) return 0;
		Application.Run(new Leiste(zeigen, ende, a.Contains("--fenster")));
		return 0;
	}

	private static int Bild(string datei)
	{
		Steuerung s = new(Einstellungen.Laden()); Fenster f = new(s);
		f.Wpf.Height = 1900; f.Wpf.ShowActivated = false; f.Wpf.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual; f.Wpf.Left = -4000; f.Wpf.Show();
		System.Windows.Forms.Timer t = new() { Interval = 5000 };
		t.Tick += (_, _) =>
		{
			// Inhalt aus dem Rollbereich lösen, damit er auch auf kleinen Bildschirmen ganz ins Bild passt
			System.Windows.Controls.ScrollViewer sv = (System.Windows.Controls.ScrollViewer)f.Wpf.Content; System.Windows.FrameworkElement i = (System.Windows.FrameworkElement)sv.Content; sv.Content = null;
			System.Windows.Controls.Border r = new() { Resources = f.Wpf.Resources, Background = f.Wpf.Background, Child = i, Width = 560 };
			System.Windows.Documents.TextElement.SetForeground(r, f.Wpf.Foreground); System.Windows.Documents.TextElement.SetFontFamily(r, f.Wpf.FontFamily); System.Windows.Documents.TextElement.SetFontSize(r, f.Wpf.FontSize);
			r.Measure(new System.Windows.Size(560, 5000)); r.Arrange(new System.Windows.Rect(r.DesiredSize)); r.UpdateLayout();
			System.Windows.Media.Imaging.RenderTargetBitmap b = new(560, (int)r.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
			b.Render(r); System.Windows.Media.Imaging.PngBitmapEncoder e = new(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b));
			using (FileStream o = File.Create(datei)) e.Save(o); Application.Exit();
		};
		t.Start(); Application.Run(); s.Dispose(); return 0;
	}
}

/// <summary>Symbol im Infobereich mit Menü.</summary>
public sealed class Leiste : ApplicationContext
{
	private readonly Steuerung _s = new(Einstellungen.Laden());
	private readonly NotifyIcon _n; private Fenster? _f; private string _bild = "";
	private readonly Dictionary<string, Icon> _icons = new();

	public Leiste(EventWaitHandle zeigen, EventWaitHandle ende, bool fenster)
	{
		_n = new NotifyIcon { ContextMenuStrip = BaueMenue(), Text = "Energie-Automatik", Icon = Symbol("grau"), Visible = true };
		_n.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Oeffne(); };
		_s.Takt += () =>
		{
			string b = _s.E.Betrieb == Betrieb.Aus || _s.VonHand ? "grau" : _s.Ziel switch { Modus.Sparen => "gruen", Modus.Mittel => "blau", _ => "orange" };
			if (b != _bild) { _bild = b; _n.Icon = Symbol(b); }
			string t = (_s.E.Betrieb == Betrieb.Probe ? T("Probe: {0}", _s.Ziel.Text()) : _s.Ziel.Text()) + "\n" + _s.Grund; if (t.Length > 120) t = t[..120];
			if (_n.Text != t) _n.Text = t;
			ZeigeMeldung();
			if (zeigen.WaitOne(0)) Oeffne();
			if (ende.WaitOne(0)) Ende();
		};
		if (fenster) Oeffne();
	}

	private ContextMenuStrip BaueMenue()
	{
		ContextMenuStrip m = new();
		ToolStripMenuItem Betr(string t, Betrieb b) { ToolStripMenuItem i = new(t, null, (_, _) => _s.WechsleBetrieb(b)); m.Opening += (_, _) => i.Checked = _s.E.Betrieb == b && !_s.VonHand; m.Items.Add(i); return i; }
		m.Items.Add(new ToolStripMenuItem(T("Fenster öffnen"), null, (_, _) => Oeffne())); m.Items.Add(new ToolStripSeparator());
		Betr(T("Automatik"), Betrieb.Automatik); Betr(T("Probebetrieb"), Betrieb.Probe); Betr(T("Aus"), Betrieb.Aus);
		m.Items.Add(new ToolStripSeparator()); m.Items.Add(new ToolStripMenuItem(T("Beenden"), null, (_, _) => Ende()));
		MenueDesign.WendeAn(m); m.Opening += (_, _) => MenueDesign.WendeAn(m); m.HandleCreated += (_, _) => Design.RundeEcken(m.Handle);
		return m;
	}

	/// <summary>Baut Menü und Fenster in der neuen Sprache auf, das Fenster an derselben Stelle.</summary>
	private void WechsleSprache()
	{
		ContextMenuStrip? alt = _n.ContextMenuStrip; _n.ContextMenuStrip = BaueMenue(); alt?.Dispose();
		if (_f == null) return;
		System.Windows.Window w = _f.Wpf; (double l, double o, double b, double h) = (w.Left, w.Top, w.Width, w.Height); double rolle = ((System.Windows.Controls.ScrollViewer)w.Content).VerticalOffset;
		w.Close();
		Oeffne(n => { n.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual; n.Left = l; n.Top = o; n.Width = b; n.Height = h; ((System.Windows.Controls.ScrollViewer)n.Content).ScrollToVerticalOffset(rolle); });
	}

	private void Oeffne(Action<System.Windows.Window>? ort = null)
	{
		if (_f == null) { _f = new Fenster(_s); _f.Geschlossen += () => _f = null; _f.SpracheNeu += WechsleSprache; if (ort != null) ort(_f.Wpf); _f.Wpf.Show(); }
		if (_f.Wpf.WindowState == System.Windows.WindowState.Minimized) _f.Wpf.WindowState = System.Windows.WindowState.Normal;
		_f.Wpf.Activate();
	}

	private System.Windows.Window? _meldung;
	/// <summary>Immer nur eine Meldung zugleich und nie über einem Vollbildprogramm.</summary>
	private void ZeigeMeldung()
	{
		if (_meldung != null || _s.Meldungen.Count == 0 || _s.Lage is not { Vollbild: false }) return;
		var (text, name, kerne) = _s.Meldungen.Dequeue(); if (_s.E.NieMelden.Contains(name)) return;
		_meldung = Meldung.Baue(text, kerne, () => { _s.E.NieMelden.Add(name); _s.E.Speichern(); Protokoll.Schreibe(T("Wird nie gemeldet: {0}", name)); _f?.ZeigeNie(); });
		_meldung.Closed += (_, _) => _meldung = null; _meldung.Show();
	}

	private void Ende()
	{
		_s.BeendeVergleich(T("Vergleich abgebrochen"));
		if (_s.E.Betrieb == Betrieb.Automatik) _s.StelleOriginalHer();
		_s.StelleBildrateHer();
		Protokoll.Schreibe(T("beendet")); _n.Visible = false; _s.Dispose(); ExitThread();
	}

	private Icon Symbol(string farbe)
	{
		if (_icons.TryGetValue(farbe, out Icon? i)) return i;
		using Bitmap b = new(32, 32); using (Graphics g = Graphics.FromImage(b))
		{
			g.SmoothingMode = SmoothingMode.AntiAlias;
			using SolidBrush f = new(ColorTranslator.FromHtml(farbe switch { "gruen" => "#22A559", "blau" => "#4C8DF6", "orange" => "#F08A24", _ => "#80808A" }));
			g.FillEllipse(f, 1, 1, 30, 30);
			g.FillPolygon(Brushes.White, new PointF[] { new(18, 4.5f), new(8.5f, 18), new(15, 18), new(13.5f, 27.5f), new(23.5f, 13.5f), new(17, 13.5f) });
		}
		return _icons[farbe] = Icon.FromHandle(b.GetHicon());
	}
}

/// <summary>Prüft die Entscheidungslogik mit gedachten Messwerten, ohne etwas umzuschalten.</summary>
internal static class Selbsttest
{
	/// <summary>Senkt die Bildrate des Notebook-Bildschirms je 12 s, misst den Chip und stellt sie wieder her.</summary>
	public static int Bildraten(string datei)
	{
		List<string> aus = new(); string? g = Bildrate.Intern(); if (g == null) { File.WriteAllText(datei, T("kein eingebauter Bildschirm")); return 1; }
		int normal = Bildrate.Normal(g), vorher = Bildrate.Jetzt(g), fehler = 0; aus.Add(T("{0}: jetzt {1} Hz, normal {2} Hz, möglich {3}", g, vorher, normal, string.Join(", ", Bildrate.Raten(g))));
		try
		{
			foreach (int hz in new[] { vorher, 48, 60, vorher, 48, 60, vorher })
			{
				bool ok = Bildrate.Setze(g, hz); if (!ok) fehler++;
				Thread.Sleep(3000); using Messung m = new(); m.Miss(_ => false); List<double> w = new(), k = new(); for (int i = 0; i < 9; i++) { Thread.Sleep(1000); if (m.Miss(_ => false) is Lage l) { w.Add(l.ChipWatt); k.Add(l.Kerne); } }
				w.Sort(); aus.Add(T("{0} Hz: angenommen {1}, gelesen {2}, Chip Median {3:N1} W (min {4:N1}, max {5:N1}), {6:N2} Kerne, dwm {7:N1} %", hz, ok, Bildrate.Jetzt(g), w[w.Count / 2], w[0], w[^1], k.Average(), m.DwmKern * 100));
			}
		}
		finally { Bildrate.Setze(g, vorher); }
		aus.Add(T("danach {0} Hz, eingestellt {1} Hz", Bildrate.Jetzt(g), Bildrate.Normal(g))); File.WriteAllLines(datei, aus); return fehler;
	}

	public static int Lauf(string datei)
	{
		Einstellungen.Ordner = Path.Combine(Path.GetTempPath(), "Energie-Automatik-Selbsttest"); // die Probe-Bilanz darf die echte nicht überschreiben
		List<string> aus = new(); int fehler = 0;
		void Pruefe(string was, Modus ist, Modus soll) { bool ok = ist == soll; if (!ok) fehler++; aus.Add($"{(ok ? "ok    " : T("FEHLER"))} {was}: {ist.Text()}{(ok ? "" : T(", erwartet {0}", soll.Text()))}"); }
		Lage L(double k = 0.2, double g = 3, bool akku = false, bool spiel = false, string laeuft = "", string vorn = "") => new(k, g, 8, akku, spiel, new HashSet<string> { laeuft }, vorn);
		Modus Nach(Entscheider e, Lage l, int s) { Modus m = 0; for (int i = 0; i < s; i++) m = e.Entscheide(l, 1).Modus; return m; }
		Einstellungen n = new(); Entscheider x = new(n);
		Pruefe(T("Ruhe"), Nach(x, L(), 10), Modus.Sparen);
		Pruefe(T("CPU-Spitze 2 s zählt nicht"), Nach(x, L(16), 2), Modus.Sparen);
		Pruefe(T("wieder Ruhe"), Nach(x, L(), 5), Modus.Sparen);
		Pruefe(T("1,5 Kerne 3 s"), Nach(x, L(1.5), 3), Modus.Mittel);
		Pruefe(T("0,7 Kerne halten"), Nach(x, L(0.7), 100), Modus.Mittel);
		Pruefe(T("alle Kerne 3 s"), Nach(x, L(30), 3), Modus.Leistung);
		Pruefe(T("Pause 44 s hält"), Nach(x, L(), 44), Modus.Leistung);
		Pruefe(T("Last setzt Wartezeit zurück"), Nach(x, L(8), 1), Modus.Leistung);
		Pruefe(T("wieder 44 s hält"), Nach(x, L(), 44), Modus.Leistung);
		Pruefe(T("45 s Ruhe"), Nach(x, L(), 1), Modus.Sparen);
		Pruefe(T("Grafik 20 W 3 s"), Nach(x, L(g: 20), 3), Modus.Leistung);
		x = new(n); Pruefe(T("Spiel sofort"), Nach(x, L(spiel: true), 1), Modus.Leistung); Pruefe(T("Spiel zu Ende"), Nach(x, L(), 1), Modus.Sparen);
		n.Programme.Add(new Regel { Name = "spiel" }); n.Programme.Add(new Regel { Name = "vlc", Modus = Modus.Sparen }); n.Programme.Add(new Regel { Name = "editor", Modus = Modus.Mittel });
		x = new(n); Pruefe(T("Programm sofort"), Nach(x, L(laeuft: "spiel"), 1), Modus.Leistung);
		x = new(n); Pruefe(T("Programm ausbalanciert"), Nach(x, L(laeuft: "editor"), 1), Modus.Mittel); Pruefe(T("dazu Volllast"), Nach(x, L(20, laeuft: "editor"), 3), Modus.Leistung);
		x = new(n); Pruefe(T("Videoplayer vorn trotz Grafik"), Nach(x, L(g: 20, vorn: "vlc"), 10), Modus.Sparen);
		x = new(new()); Pruefe(T("Grafik 60 % ohne Wattzähler"), Nach(x, L() with { GpuProzent = 60 }, 3), Modus.Leistung); Pruefe(T("Grafik 20 % ohne Wattzähler"), Nach(new(new()), L(g: 30) with { GpuProzent = 20 }, 3), Modus.Sparen);
		n.AkkuMax = Modus.Mittel; x = new(n); Pruefe(T("Akku-Grenze"), Nach(x, L(30, akku: true), 5), Modus.Mittel); Pruefe(T("Netz ohne Grenze"), Nach(x, L(30), 5), Modus.Leistung);
		n.NetzRuhe = Modus.Mittel; x = new(n); Pruefe(T("Netz-Ruhe Ausbalanciert"), Nach(x, L(), 5), Modus.Mittel);
		void Hz(string was, bool ist, bool soll) { if (ist != soll) fehler++; aus.Add($"{(ist == soll ? "ok    " : T("FEHLER"))} {T("Bildrate {0}", was)}: {(ist ? T("niedrig") : T("normal"))}"); }
		n = new(); n.Programme.Add(new Regel { Name = "spiel" });
		Hz(T("am Netz"), Entscheider.WenigerHz(n, L()), false); Hz(T("auf Akku"), Entscheider.WenigerHz(n, L(akku: true)), true);
		Hz(T("auf Akku unter Last"), Entscheider.WenigerHz(n, L(30, 20, akku: true)), true); Hz(T("Vollbildspiel auf Akku"), Entscheider.WenigerHz(n, L(akku: true, spiel: true)), false);
		Hz(T("Programm mit Beste Leistung vorn"), Entscheider.WenigerHz(n, L(akku: true, vorn: "spiel")), false);
		string v = Entscheider.SpielVorn("", n, L(g: 20, akku: true, vorn: "gta") with { Vollbild = true }); Hz(T("randloses Spiel auf Akku"), Entscheider.WenigerHz(n, L(akku: true, vorn: "gta"), v), false);
		v = Entscheider.SpielVorn(v, n, L(g: 3, akku: true, vorn: "gta")); Hz(T("randloses Spiel im Menü"), Entscheider.WenigerHz(n, L(akku: true, vorn: "gta"), v), false);
		v = Entscheider.SpielVorn(v, n, L(akku: true, vorn: "explorer")); Hz(T("Spiel verlassen"), Entscheider.WenigerHz(n, L(akku: true, vorn: "explorer"), v), true);
		v = Entscheider.SpielVorn("", n, L(g: 4, akku: true, vorn: "brave") with { Vollbild = true }); Hz(T("Video im Vollbild"), Entscheider.WenigerHz(n, L(akku: true, vorn: "brave"), v), true);
		n.AkkuHz = 0; Hz(T("abgeschaltet"), Entscheider.WenigerHz(n, L(akku: true)), false); n.AkkuHz = 48; n.Betrieb = Betrieb.Aus; Hz(T("Betrieb Aus"), Entscheider.WenigerHz(n, L(akku: true)), false);
		void Ok(string was, bool ok, string mehr = "") { if (!ok) fehler++; aus.Add($"{(ok ? "ok    " : T("FEHLER"))} {was}{(mehr.Length > 0 ? ": " + mehr : "")}"); }
		int Meld(Melder me, string prog, double k, string vorn, int sek) { int z = 0; for (int i = 0; i < sek; i++) z += me.Nimm(new Dictionary<string, double> { [prog] = k }, vorn, 0.3, 1).Count; return z; }
		Melder me = new(); Ok(T("Melder: 4 Minuten reichen nicht"), Meld(me, "x", 0.5, "a", 299) == 0); Ok(T("Melder: nach 5 Minuten eine Meldung"), Meld(me, "x", 0.5, "a", 1) == 1);
		Ok(T("Melder: derselbe Vorfall nicht noch einmal"), Meld(me, "x", 0.5, "a", 7200) == 0);
		Meld(me, "x", 0, "a", 60); Ok(T("Melder: neuer Vorfall nach über einer Stunde"), Meld(me, "x", 0.5, "a", 600) == 1);
		Meld(me, "x", 0, "a", 60); Ok(T("Melder: neuer Vorfall innerhalb der Stunde nicht"), Meld(me, "x", 0.5, "a", 600) == 0);
		Ok(T("Melder: wenig Last nie"), Meld(new(), "x", 0.2, "a", 3600) == 0); Ok(T("Melder: Vordergrund nie"), Meld(new(), "x", 3, "x", 3600) == 0);
		string Verg(Func<Vergleich, double> watt, Func<int, bool> ruhig) { Vergleich ve = new(); for (int i = 0; i < 9999 && !ve.Fertig; i++) ve.Nimm(watt(ve), ruhig(i), 1); return Vergleich.Auswerten(ve.Punkte, 48, 120, 69); }
		string t1 = Verg(ve => 10 + ve.Nr * 0.05 + (ve.Jetzt.Niedrig ? 0 : 2) + (ve.Jetzt.Modus == Modus.Leistung ? 1 : 0), _ => true);
		Ok(T("Vergleich: 2 W und 1 W trotz Drift"), t1.Split('\n')[0].Contains(F($"Hz: {T("spart")} {2.0:N1} W")) && t1.Split('\n')[1].Contains(F($": {T("spart")} {1.0:N1} W")), t1.Replace("\n", " | "));
		string t2 = Verg(_ => 10, _ => true); Ok(T("Vergleich: gleich"), t2.Split(T("kein klarer Unterschied")).Length == 3, t2.Replace("\n", " | "));
		string t3 = Verg(_ => 10, _ => false); string t4 = Verg(ve => 10 + ve.Nr * 37 % 11 / 4.0, _ => true); Ok(T("Vergleich: Zufall ist kein Ergebnis"), !t4.Contains(T("spart")) && !t4.Contains(T("kostet")), t4.Replace("\n", " | "));
		Ok(T("Vergleich: unruhig"), t3 == T("Zu unruhig zum Vergleichen: Im Hintergrund lief zu viel."), t3);
		Bilanz bi = new(); for (int i = 0; i < 600; i++) bi.Nimm(new Akkustand(10, 60, 69), true, 1); Ok(T("Bilanz"), bi.Schnitt(true).StartsWith(F($"{10.0:N1} W")) && bi.Schnitt(true).EndsWith(T("{0} Std. {1} Min.", 6, 54)) && bi.Schnitt(false) == T("noch zu wenig Messzeit"), bi.Schnitt(true));
		using Messung m = new(); m.Miss(_ => false); Thread.Sleep(1500); Lage? w = m.Miss(_ => false);
		bool echt = w != null && (!m.WattVorhanden || w.ChipWatt > 1) && (!m.GrafikProzent || w.GpuProzent >= 0) && w.Laufend.Contains("explorer") && w.Laufend.Contains("dwm"); if (!echt) fehler++;
		aus.Add($"{(echt ? "ok    " : T("FEHLER"))} " + T("echte Messung: {0:N2} Kerne, Chip {1:N1} W, Grafik {2}, dwm {3:N2}, {4} Programme, vorn {5}", w?.Kerne, w?.ChipWatt, w?.GrafikText, m.DwmKern, w?.Laufend.Count, w?.Vordergrund));
		aus.Add(T("Modus jetzt {0}, Netz {1}, Akku {2}", Energie.Jetzt(), Energie.Netz(), Energie.Akku())); aus.Add(fehler == 0 ? T("ALLES OK") : T("{0} FEHLER", fehler));
		File.WriteAllLines(datei, aus); return fehler;
	}
}
