using System.Drawing;

namespace LSMDisplayResizer.Monitors;

/// <summary>Ein angeschlossener Monitor mit stabiler Kennung und aktuellen Abmessungen (echte Pixel).</summary>
/// <param name="Handle">HMONITOR (ändert sich bei Anzeigeänderungen).</param>
/// <param name="DeviceName">GDI-Name, z. B. "\\.\DISPLAY1" (nicht stabil).</param>
/// <param name="DeviceId">Stabile Geräte-ID (Geräteschnittstellenpfad aus EnumDisplayDevices).</param>
/// <param name="ModelKey">Hersteller/Modell aus der Geräte-ID, z. B. "DEL4127".</param>
/// <param name="FriendlyName">Lesbarer Name, z. B. "DELL U2720Q".</param>
/// <param name="Bounds">Gesamter Monitorbereich (rcMonitor).</param>
/// <param name="WorkArea">Arbeitsbereich ohne Taskleiste (rcWork).</param>
/// <param name="Scale">Anzeigeskalierung (1,0 = 100 %, 2,0 = 200 %).</param>
/// <param name="StableKey">Kennung, die über An-/Abdocken hinweg gleich bleibt (EDID-Seriennummer, siehe MonitorManager).</param>
/// <param name="IsPlaceholder">
/// Ersatzanzeige ohne angeschlossenen Monitor: Windows hält beim Abstecken mit zugeklapptem Notebook kurz einen
/// Ausgang mit 1024×768 aktiv, an dem kein Monitorgerät hängt.
/// </param>
/// <param name="Parent">Bei einem virtuellen Bereich eines geteilten Monitors der ganze Monitor (siehe <see cref="MonitorSplit"/>).</param>
/// <param name="Part">Nummer des Bereichs von links (1, 2), 0 = ganzer Monitor.</param>
internal sealed record MonitorDescriptor(
    IntPtr Handle,
    string DeviceName,
    string DeviceId,
    string ModelKey,
    string FriendlyName,
    Rectangle Bounds,
    Rectangle WorkArea,
    bool IsPrimary,
    double Scale = 1.0,
    string StableKey = "",
    bool IsPlaceholder = false,
    MonitorDescriptor? Parent = null,
    int Part = 0)
{
    /// <summary>Virtueller Bereich eines geteilten Monitors.</summary>
    public bool IsPart => Parent != null;

    /// <summary>Der ganze (physische) Monitor – bei einem Bereich der geteilte Monitor, sonst dieser.</summary>
    public MonitorDescriptor Whole => Parent ?? this;

    /// <summary>Nur Ersatzanzeigen aktiv (siehe <see cref="IsPlaceholder"/>) – kein echter Monitor angeschlossen.</summary>
    /// <remarks>
    /// Nicht in einer Remotedesktop-Sitzung: Deren Anzeigen haben ebenfalls kein Monitorgerät – sie als Ersatzanzeige zu
    /// werten, würde die Fensterverwaltung bis zur nächsten Anzeigeänderung einfrieren.
    /// </remarks>
    public static bool OnlyPlaceholders(IReadOnlyCollection<MonitorDescriptor> monitors) =>
        monitors.Count > 0 && monitors.All(m => m.IsPlaceholder) && !System.Windows.Forms.SystemInformation.TerminalServerSession;

    /// <summary>Stabile Kennung, ersatzweise die Geräte-ID.</summary>
    public string Key => string.IsNullOrEmpty(StableKey) ? DeviceId : StableKey;

    public string ShortDeviceName => DeviceName.Replace(@"\\.\", string.Empty);

    public string DisplayName => Parent is { } whole
        ? whole.DisplayName + Localization.L.T(Part == 1 ? ", linker Bereich" : ", rechter Bereich")
        : $"{FriendlyName} – {ShortDeviceName} ({Bounds.Width}×{Bounds.Height}){(IsPrimary ? Localization.L.T(", Hauptmonitor") : string.Empty)}";

    /// <summary>
    /// Holt den Modellteil aus einem Geräteschnittstellenpfad:
    /// "\\?\DISPLAY#DEL4127#5&amp;1a2b&amp;0&amp;UID4353#{e6f07b5f-...}" → "DEL4127".
    /// </summary>
    public static string ExtractModelKey(string? deviceId)
    {
        if (string.IsNullOrEmpty(deviceId)) return string.Empty;
        string[] parts = deviceId.Split('#');
        return parts.Length >= 3 && parts[0].EndsWith("DISPLAY", StringComparison.OrdinalIgnoreCase)
            ? parts[1].ToUpperInvariant()
            : string.Empty;
    }
}
