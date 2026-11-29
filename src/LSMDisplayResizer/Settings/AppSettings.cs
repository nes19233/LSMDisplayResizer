namespace LSMDisplayResizer.Settings;

/// <summary>Alle Einstellungen der App. Wird als JSON gespeichert.</summary>
internal sealed class AppSettings
{
    /// <summary>Automatische Anpassung aktiv (false = pausiert).</summary>
    public bool Enabled { get; set; } = true;

    public ResizeMode Mode { get; set; } = ResizeMode.Percent;

    /// <summary>
    /// Prozentual: Wie stark die Höhe mit dem Arbeitsbereich mitskaliert (0–100 %). 100 = voll proportional,
    /// 0 = Höhe in Pixeln bleibt. Standard 67 % – die Höhe passt sich etwa zu zwei Dritteln an.
    /// </summary>
    public int PercentHeightScaling { get; set; } = 67;

    /// <summary>
    /// Prozentual: Seitenverhältnis des Fensters beibehalten – die Breite behält ihren Anteil an der Bildschirmbreite,
    /// die Höhe folgt; nur wenn der Bildschirm nicht hoch genug ist, wird die Höhe gekürzt (<see cref="PercentHeightScaling"/>
    /// gilt dann nicht). Bei false: Breite voll proportional, nur die Höhe gedämpft.
    /// </summary>
    public bool PercentKeepAspectRatio { get; set; } = true;

    /// <summary>Feste Regeln (nur im Modus <see cref="ResizeMode.FixedRules"/>).</summary>
    public List<FixedRule> Rules { get; set; } = [];

    /// <summary>Im Modus "Feste Regeln": Fenster ohne passende Regel prozentual anpassen.</summary>
    public bool PercentFallbackWithoutRule { get; set; }

    /// <summary>
    /// Beim Ziehen mit der Maus bleibt die linke obere Ecke dort, wo das Fenster abgelegt wurde.
    /// Bei false wird auch die Position relativ zum Arbeitsbereich übertragen.
    /// </summary>
    public bool KeepDropPositionOnDrag { get; set; } = true;

    /// <summary>Prozessnamen (z. B. "game.exe"), deren Fenster nie angepasst werden.</summary>
    public List<string> ExcludedProcesses { get; set; } = [];

    /// <summary>Globales Tastenkürzel für die manuelle Anpassung des aktiven Fensters.</summary>
    public bool HotkeyEnabled { get; set; }

    public Keys Hotkey { get; set; } = Keys.Control | Keys.Alt | Keys.R;

    /// <summary>
    /// Fenster, die die volle Höhe des Arbeitsbereichs nutzen (angedockt bzw. von Windows nur aufgezogen statt
    /// maximiert), wie maximierte Fenster behandeln: Größe nicht merken, nicht anpassen.
    /// </summary>
    public bool TreatFullHeightAsSnapped { get; set; } = true;

    /// <summary>
    /// Breite Monitore (Seitenverhältnis ab 2:1, z. B. 3440 × 1440) wie zwei Monitore behandeln: Fenster werden auf einen
    /// virtuellen Bereich umgerechnet statt auf die ganze Breite, und beim Umschalten zwischen Bild-neben-Bild und einem
    /// Bild kommen sie an dieselbe Stelle (siehe <see cref="Monitors.MonitorSplit"/>).
    /// </summary>
    public bool SplitWideMonitors { get; set; } = true;

    /// <summary>Anteil des linken Bereichs an der Breite eines geteilten Monitors in Prozent (20–80).</summary>
    public int SplitLeftPercent { get; set; } = 50;

    /// <summary>
    /// Bei einem neu angeschlossenen breiten Monitor (ab 2:1) fragen, ob er als ein Bildschirm oder als zwei Bereiche
    /// behandelt werden soll. Die Wahl gilt je Monitor (siehe <see cref="Monitors.MonitorProfileStore"/>).
    /// </summary>
    public bool AskForNewMonitors { get; set; } = true;

    /// <summary>
    /// Maximieren (Schaltfläche, Doppelklick auf die Titelleiste) füllt auf einem geteilten Monitor nur den Bereich unter
    /// dem Mauszeiger. Noch einmal maximieren oder dabei Umschalt halten ergibt den ganzen Monitor.
    /// </summary>
    public bool MaximizeToSplitArea { get; set; }

    /// <summary>
    /// Nach Anzeigeänderungen (An-/Abdocken, Monitor ab-/angesteckt, Standby) Fenster, die Windows auf einen
    /// anderen Monitor geschoben hat, anpassen – ausgehend von ihrem Zustand vor der Änderung.
    /// </summary>
    public bool AdjustAfterDisplayChange { get; set; } = true;

    /// <summary>
    /// Anordnung pro Monitorkonstellation merken: Nach einem Wechsel in eine bekannte Konstellation (z. B. wieder
    /// angedockt) kommen Fenster auf ihren Monitor zurück – normale mit Position und Größe, maximierte nur auf den Monitor.
    /// </summary>
    public bool RestoreLayoutPerConfiguration { get; set; } = true;

    /// <summary>Wartezeit nach einer Anzeigeänderung, bis Windows die Fenster umgeräumt hat.</summary>
    public int DisplayChangeDelaySeconds { get; set; } = 8;

    /// <summary>Wartezeit nach der letzten Positionsänderung (Tastatur/Programm), bevor geprüft wird.</summary>
    public int DebounceMilliseconds { get; set; } = 300;

    /// <summary>Ausführliches Log, z. B. warum ein Fenster ignoriert wurde.</summary>
    public bool VerboseLog { get; set; }

    /// <summary>Einmal täglich bei GitHub nach einer neuen Version suchen und darauf hinweisen.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Sprache der Oberfläche: "auto" (Windows-Sprache), "de" oder "en".</summary>
    public string Language { get; set; } = "auto";

    /// <summary>Monitorübergreifendes Hintergrundbild.</summary>
    public WallpaperSettings Wallpaper { get; set; } = new();

    /// <summary>Feine Trennlinie zwischen den Monitoren.</summary>
    public SeparatorSettings Separator { get; set; } = new();

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.Rules = Rules.Select(r => r.Clone()).ToList();
        copy.ExcludedProcesses = [.. ExcludedProcesses];
        copy.Wallpaper = Wallpaper.Clone();
        copy.Separator = Separator.Clone();
        return copy;
    }

    /// <summary>Korrigiert unplausible Werte (z. B. nach Handbearbeitung der JSON-Datei).</summary>
    public void Normalize()
    {
        Rules = (Rules ?? []).Where(r => r != null).ToList();
        foreach (var rule in Rules) rule.Normalize();
        Rules.RemoveAll(r => r.ProcessName.Length == 0);

        ExcludedProcesses = (ExcludedProcesses ?? [])
            .Select(NormalizeProcessName)
            .Where(p => p.Length > 0 && p != FixedRule.Any)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        DebounceMilliseconds = Math.Clamp(DebounceMilliseconds, 50, 5000);
        DisplayChangeDelaySeconds = Math.Clamp(DisplayChangeDelaySeconds, 2, 60);
        PercentHeightScaling = Math.Clamp(PercentHeightScaling, 0, 100);
        SplitLeftPercent = Math.Clamp(SplitLeftPercent, Monitors.MonitorSplit.MinPercent, Monitors.MonitorSplit.MaxPercent);
        if (Language is not ("auto" or "de" or "en")) Language = "auto";
        if (!Enum.IsDefined(Mode)) Mode = ResizeMode.Percent;
        Wallpaper ??= new WallpaperSettings();
        Wallpaper.Normalize();
        Separator ??= new SeparatorSettings();
        Separator.Normalize();
    }

    /// <summary>"Game" → "game.exe", "C:\x\Game.EXE" → "game.exe", "*" bleibt "*".</summary>
    public static string NormalizeProcessName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        string n = name.Trim().Trim('"');
        if (n == FixedRule.Any) return n;
        n = Path.GetFileName(n);
        if (n.Length == 0) return string.Empty;
        if (!n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n += ".exe";
        return n.ToLowerInvariant();
    }
}
