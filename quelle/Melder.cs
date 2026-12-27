using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace EnergieAutomatik;

/// <summary>Findet Programme, die im Hintergrund minutenlang rechnen. Reine Logik, beendet nichts.</summary>
public sealed class Melder
{
	public const int Minuten = 5;
	public static double MinuteSek = 60;
	private sealed class Stand { public double Zeit; public int Lang; public double Summe; public bool Gemeldet; public double Sperre; }
	private readonly Dictionary<string, Stand> _s = new(); private readonly HashSet<string> _vorn = new(); private double _zeit;

	public void Zuruecksetzen() { foreach (Stand s in _s.Values) { s.Zeit = s.Summe = 0; s.Lang = 0; } _vorn.Clear(); _zeit = 0; }

	/// <summary>Meldet ein Programm einmal je Vorfall und frühestens nach einer Stunde erneut.</summary>
	public List<(string Name, double Kerne)> Nimm(IReadOnlyDictionary<string, double> kerne, string vorn, double grenze, double sek)
	{
		List<(string, double)> neu = new(); _zeit += sek; _vorn.Add(vorn);
		foreach (var (n, k) in kerne) { if (!_s.TryGetValue(n, out Stand? s)) { if (k < 0.02) continue; _s[n] = s = new(); } s.Zeit += k * sek; }
		if (_zeit < MinuteSek) return neu;
		foreach (var (n, s) in _s.ToArray())
		{
			double k = s.Zeit / _zeit; s.Zeit = 0; s.Sperre = Math.Max(0, s.Sperre - _zeit);
			if (k < grenze || _vorn.Contains(n)) { s.Lang = 0; s.Summe = 0; s.Gemeldet = false; if (s.Sperre <= 0) _s.Remove(n); continue; }
			s.Lang++; s.Summe += k;
			if (s.Lang >= Minuten && !s.Gemeldet && s.Sperre <= 0) { s.Gemeldet = true; s.Sperre = 60 * MinuteSek; neu.Add((n, s.Summe / s.Lang)); }
		}
		_vorn.Clear(); _zeit = 0; return neu;
	}

	[DllImport("kernel32.dll")] private static extern nint OpenProcess(uint r, bool e, int pid);
	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(nint h, uint f, StringBuilder s, ref int n);
	[DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);

	/// <summary>Beschreibung fürs Fenster; null, wenn das Programm nur aus ausgenommenen Ordnern läuft.</summary>
	public static string? Beschreibe(string name, IReadOnlyList<string> ordner)
	{
		string text = name; bool ausgenommen = false, fremd = false;
		foreach (Process p in Process.GetProcessesByName(name))
			using (p)
			{
				nint h = OpenProcess(0x1000, false, p.Id); if (h == 0) { fremd = true; continue; }
				StringBuilder b = new(1024); int n = b.Capacity; bool ok = QueryFullProcessImageNameW(h, 0, b, ref n); CloseHandle(h);
				if (!ok) { fremd = true; continue; }
				if (ordner.Any(o => b.ToString().StartsWith(o.TrimEnd('\\') + '\\', StringComparison.OrdinalIgnoreCase))) { ausgenommen = true; continue; }
				fremd = true;
				try { string? d = FileVersionInfo.GetVersionInfo(b.ToString()).FileDescription?.Trim(); if (!string.IsNullOrEmpty(d) && text == name && !d.Equals(name, StringComparison.OrdinalIgnoreCase)) text = $"{d} ({name})"; } catch { }
			}
		return ausgenommen && !fremd ? null : text;
	}
}

/// <summary>Kleines Fenster unten rechts, nimmt nie den Fokus weg und schließt sich nach einer Minute selbst.</summary>
public static class Meldung
{
	public static Window Baue(string text, double kerne, Action nie)
	{
		Window w = Design.LadeFenster("""
			<Window {{Kopf}} Title="Energie-Automatik: Stromfresser" Width="400" SizeToContent="Height" ResizeMode="NoResize" ShowActivated="False" Topmost="True" ShowInTaskbar="False"
					WindowStartupLocation="Manual" Background="{DynamicResource Bg}" Foreground="{DynamicResource Text}">
				<Window.Resources>{{Ressourcen}}</Window.Resources>
				<StackPanel Margin="18,14,18,18">
					<TextBlock x:Name="T" FontSize="15" FontWeight="SemiBold" TextWrapping="Wrap"/>
					<TextBlock x:Name="D" Foreground="{StaticResource Gedaempft}" TextWrapping="Wrap" Margin="0,4,0,14"/>
					<Grid><Grid.ColumnDefinitions><ColumnDefinition/><ColumnDefinition Width="8"/><ColumnDefinition/></Grid.ColumnDefinitions>
						<Button x:Name="Ok" Style="{StaticResource KnopfHaupt}" Content="Ignorieren"/>
						<Button x:Name="Nie" Grid.Column="2" Style="{StaticResource Knopf}" Content="Nie melden"/>
					</Grid>
				</StackPanel>
			</Window>
			""");
		((TextBlock)w.FindName("T")).Text = text;
		((TextBlock)w.FindName("D")).Text = T("Rechnet seit {0} Minuten im Hintergrund und belegt im Schnitt {1:N1} Kerne. Das kostet Akku.", Melder.Minuten, kerne);
		((Button)w.FindName("Ok")).Click += (_, _) => w.Close(); ((Button)w.FindName("Nie")).Click += (_, _) => { nie(); w.Close(); };
		w.Loaded += (_, _) => { Rect a = SystemParameters.WorkArea; w.Left = a.Right - w.ActualWidth - 12; w.Top = a.Bottom - w.ActualHeight - 12; };
		System.Windows.Threading.DispatcherTimer t = new() { Interval = TimeSpan.FromSeconds(60) }; t.Tick += (_, _) => { t.Stop(); w.Close(); }; w.Closed += (_, _) => t.Stop(); t.Start();
		return w;
	}
}
