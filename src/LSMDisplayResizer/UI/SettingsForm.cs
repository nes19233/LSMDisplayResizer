using LSMDisplayResizer.Localization;
using LSMDisplayResizer.Monitors;
using LSMDisplayResizer.Settings;
using LSMDisplayResizer.UI.Fluent;
using LSMDisplayResizer.Wallpaper;

namespace LSMDisplayResizer.UI;

/// <summary>Einstellungsfenster. Arbeitet auf einer Kopie und übergibt sie beim Speichern.</summary>
internal sealed class SettingsForm : Form
{
    private readonly AppSettings _settings;
    private readonly MonitorManager _monitors;
    private readonly Func<AppSettings, string?> _apply;

    // Allgemein
    private readonly CheckBox _chkEnabled;
    private readonly ComboBox _cmbMode;
    private readonly SettingRow _aspectRow;
    private readonly SettingRow _heightRow;
    private readonly SettingRow _fallbackRow;
    private readonly SettingRow _splitRow;
    private readonly List<SettingRow> _separatorRows = [];
    private readonly SettingsCard _autostartCard;
    private readonly NumericUpDown _numHeightScaling;
    private readonly CheckBox _chkFallback;
    private readonly CheckBox _chkKeepAspect;
    private readonly CheckBox _chkKeepDrop;
    private readonly CheckBox _chkFullHeight;
    private readonly CheckBox _chkRestoreLayout;
    private readonly CheckBox _chkSplit;
    private readonly NumericUpDown _numSplitPercent;
    private readonly CheckBox _chkMaximizeToArea;
    private readonly CheckBox _chkAskNewMonitors;
    private readonly MonitorProfileStore _profiles;
    private readonly List<(MonitorProfile Profile, ComboBox Mode, NumericUpDown Percent)> _monitorRows = [];
    private readonly CheckBox _chkSeparator;
    private readonly Button _btnSeparatorColor;
    private readonly NumericUpDown _numSeparatorThickness;
    private readonly NumericUpDown _numSeparatorOpacity;
    private Color _separatorColor;
    private readonly CheckBox _chkAfterDisplayChange;
    private readonly NumericUpDown _numDisplayDelay;
    private readonly CheckBox _chkHotkey;
    private readonly TextBox _txtHotkey;
    private readonly CheckBox _chkAutostart;
    private readonly CheckBox _chkVerbose;
    private readonly CheckBox _chkUpdates;
    private readonly ComboBox _cmbLanguage;
    private readonly Action _reopen;
    private readonly Action<IWin32Window?> _resetMemory;
    private readonly string _initialLanguage;

    // Regeln
    private readonly ListView _rules;
    private readonly Label _lblRulesModeHint;
    private readonly Button _btnEdit;
    private readonly Button _btnDelete;

    // Ausschlussliste
    private readonly ListBox _excluded;
    private readonly ComboBox _cmbExclude;

    // Hintergrundbild
    private readonly WallpaperPage _wallpaperPage;
    private readonly WallpaperService _wallpaper;

    // Navigation
    private readonly List<(NavItem Item, string Title, Control Page)> _pages = [];
    private readonly List<(SettingsCard Card, Control Page)> _cards = [];
    private readonly SearchBox _search;
    private readonly Label _pageTitle;
    private readonly Panel _pageHost;

    private Keys _hotkey;

    public SettingsForm(AppSettings settings, MonitorManager monitors, WallpaperService wallpaper,
        Func<AppSettings, string?> apply, Action showLog, Action reopen, Action<IWin32Window?> checkForUpdates,
        Action<IWin32Window?> resetMemory, MonitorProfileStore profiles)
    {
        _profiles = profiles;
        _resetMemory = resetMemory;
        _settings = settings;
        _reopen = reopen;
        _initialLanguage = settings.Language;
        _wallpaper = wallpaper;
        _monitors = monitors;
        _apply = apply;
        _hotkey = settings.Hotkey;

        Theme.Refresh();
        var palette = Theme.Current;

        SuspendLayout();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = L.F("{0} – Einstellungen", AppInfo.Name);
        Tag = L.NoTranslate; // Titel ist schon übersetzt
        Icon = AppIcons.LoadForm();
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1040, 760);
        MinimumSize = new Size(720, 520);
        // Bei hoher Skalierung (z. B. 175 % auf einem kleinen Laptop) ist das Fenster sonst höher als der Bildschirm und
        // OK/Abbrechen liegen außerhalb – auf den Arbeitsbereich begrenzen (der Inhalt lässt sich scrollen).
        Load += (_, _) =>
        {
            var work = Screen.FromPoint(Cursor.Position).WorkingArea;
            if (Width > work.Width || Height > work.Height)
            {
                Size = new Size(Math.Min(Width, work.Width), Math.Min(Height, work.Height));
                Location = new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2);
            }
        };

        // ---------------- Allgemein ----------------
        var general = NewPage();

        _chkEnabled = Ui.Toggle();
        var enabledCard = Card(general, Theme.Icons.Resize, "Automatische Anpassung aktiv",
            "Wird ein Fenster auf einen anderen Monitor verschoben, passt die App seine Größe an. " +
            "Maximierte, minimierte und Vollbild-Fenster bleiben unverändert.", _chkEnabled);
        enabledCard.Title.Font = new Font(Theme.SemiboldFont, 10F);

        Ui.AddRow(general, Ui.Heading("Größe umrechnen"));
        _cmbMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190 };
        _cmbMode.Items.AddRange(["Prozentual", "Feste Regeln"]);
        var modeCard = Card(general, Theme.Icons.Mode, "Modus",
            "„Prozentual“ überträgt Größe und Position relativ zum Arbeitsbereich, „Feste Regeln“ nutzt die Zielgröße je Programm und Monitor.",
            _cmbMode);
        modeCard.SetDetails("Prozentual: Größe und Position relativ zum Arbeitsbereich (ohne Taskleiste) übertragen – " +
                            "z. B. 60 % Breite auf Monitor A → 60 % Breite auf Monitor B.");
        _chkKeepAspect = Ui.Toggle();
        _aspectRow = modeCard.AddRow("Seitenverhältnis der Fenster beibehalten",
            "Die Breite behält ihren Anteil an der Bildschirmbreite, die Höhe folgt der Form des Fensters. " +
            "Reicht der Platz dafür nicht, wird das Fenster mit gleicher Form kleiner – zurück auf dem größeren " +
            "Bildschirm bekommt es seine alte Größe wieder. „Höhe mitskalieren“ gilt nur, wenn das ausgeschaltet ist.", _chkKeepAspect);
        _numHeightScaling = Number(0, 100);
        _heightRow = modeCard.AddRow("Höhe mitskalieren",
            "100 % = Höhe wächst/schrumpft voll mit dem Arbeitsbereich, 0 % = sichtbare Höhe bleibt gleich. " +
            "Standard 67 %: Die Höhe passt sich etwa zu zwei Dritteln an. Unterschiedliche Skalierung (z. B. Laptop 200 %, " +
            "Monitor 100 %) wird berücksichtigt.", _numHeightScaling, Ui.Unit("%"));
        _chkFallback = Ui.Toggle();
        _fallbackRow = modeCard.AddRow("Fenster ohne passende Regel prozentual anpassen", null, _chkFallback);

        Ui.AddRow(general, Ui.Heading("Verhalten"));
        _chkKeepDrop = Ui.Toggle();
        Card(general, Theme.Icons.Drag, "Beim Ziehen mit der Maus die Ablageposition beibehalten",
            "Nur die Größe ändert sich, die linke obere Ecke bleibt, wo das Fenster losgelassen wurde. " +
            "Bei Win+Umschalt+Pfeil wird die Position immer relativ übertragen.", _chkKeepDrop);

        _chkFullHeight = Ui.Toggle();
        Card(general, Theme.Icons.FullHeight, "Fenster mit voller Bildschirmhöhe wie angedockte behandeln",
            "Windows zieht angedockte Fenster (z. B. linke Bildschirmhälfte) oft nur auf volle Höhe, statt sie zu " +
            "maximieren. Solche Fenster werden dann wie maximierte behandelt: Ihre Größe wird nicht gemerkt, es gilt " +
            "weiter die letzte normale Größe.", _chkFullHeight);

        _chkRestoreLayout = Ui.Toggle();
        var layoutCard = Card(general, Theme.Icons.Layout, "Monitor jedes Fensters pro Monitorkonstellation merken",
            "Beim erneuten Andocken kommt jedes Fenster auf den Monitor zurück, auf dem es in dieser Konstellation zuletzt war.",
            _chkRestoreLayout);
        layoutCard.SetDetails("Wechselt man z. B. vom Laptop allein wieder auf Laptop + zwei Monitore, kommt jedes Fenster auf den " +
                              "Monitor zurück, auf dem es in dieser Konstellation zuletzt war. Die Größe wird dabei wie bei jedem " +
                              "Monitorwechsel vom letzten nicht-maximierten Zustand aus umgerechnet, maximierte bleiben maximiert. Monitore werden an ihrer Seriennummer erkannt. Gilt für Fenster, die zwischendurch " +
                              "geöffnet bleiben.");

        _chkAfterDisplayChange = Ui.Toggle();
        _numDisplayDelay = Number(2, 60);
        var dockCard = Card(general, Theme.Icons.Dock, "Nach An-/Abdocken und Monitorwechseln Fenster anpassen",
            "Wartet, bis Windows die Fenster umgeräumt hat – höchstens so lange.",
            _numDisplayDelay, Ui.Unit("Sekunden"), _chkAfterDisplayChange);
        dockCard.SetDetails("Wird z. B. der Laptop von der Dockingstation abgezogen, räumt Windows die Fenster auf die verbliebenen " +
                            "Monitore um. Sobald ein Fenster nicht mehr bewegt wird, passt die App es ausgehend von seinem Zustand " +
                            "vorher an, sodass Position und Größenverhältnis wieder stimmen – meist nach 2–3 Sekunden. Die Höchstdauer " +
                            "greift nur, wenn Windows nicht zur Ruhe kommt.");

        Card(general, Theme.Icons.Reset, "Gemerkte Fensteranordnung zurücksetzen",
            "Löscht alles Gemerkte (Größen, Monitore, Anordnungen je Konstellation) und merkt sich die aktuelle " +
            "Anordnung der offenen Fenster neu – z. B. wenn sich falsche Größen festgesetzt haben.",
            Ui.Button("Zurücksetzen …", (_, _) => _resetMemory(this)));
        Ui.AddFiller(general);

        // ---------------- Breite Monitore ----------------
        var wide = NewPage();
        var intro = Ui.Text("Angedockte Fenster (Windows-Andocken, z. B. Win+Pfeil links oder das Andock-Layout an der " +
                            "Maximieren-Schaltfläche) merkt sich die App immer – samt Bereich und auch über das Minimieren " +
                            "hinweg – und setzt sie nach einem Monitorwechsel wieder an diese Stelle. Zieht man ein angedocktes " +
                            "Fenster heraus, bekommt es die passende Größe für den Monitor, auf dem es landet.", hint: true);
        intro.Margin = new Padding(2, 0, 3, 10);
        Ui.AddRow(wide, intro);

        _chkSplit = Ui.Toggle();
        var splitCard = Card(wide, Theme.Icons.Split, "Breite Monitore (ab 2:1) in zwei Bereiche teilen",
            "Ein geteilter Monitor wird wie zwei Bildschirme behandelt. Gilt für Monitore ohne eigene Wahl.", _chkSplit);
        splitCard.SetDetails("Ein geteilter Monitor wird wie zwei Bildschirme behandelt: Fenster werden auf einen Bereich " +
                             "umgerechnet statt auf die ganze Breite (60 % der Laptopbreite → 60 % eines Bereichs), ein maximiertes " +
                             "Fenster füllt einen Bereich, und beim Umschalten zwischen Bild-neben-Bild und einem Bild bleibt jedes " +
                             "Fenster auf seiner Hälfte. Verschiebt man in Windows den Teiler zwischen zwei nebeneinander angedockten " +
                             "Fenstern, folgt die Teilung diesem Teiler.");
        _numSplitPercent = Number(MonitorSplit.MinPercent, MonitorSplit.MaxPercent, 5);
        _splitRow = splitCard.AddRow("Linker Bereich", null, _numSplitPercent, Ui.Unit("%"));

        _chkMaximizeToArea = Ui.Toggle();
        var maxCard = Card(wide, Theme.Icons.Maximize, "Maximieren füllt nur den Bereich unter dem Mauszeiger",
            "Noch einmal maximieren oder dabei die Umschalttaste halten ergibt den ganzen Monitor.", _chkMaximizeToArea);
        maxCard.SetDetails("Gilt für die Maximieren-Schaltfläche und den Doppelklick auf die Titelleiste. Noch einmal maximieren " +
                           "oder dabei die Umschalttaste halten ergibt den ganzen Monitor. Windows selbst kennt die Bereiche nicht: " +
                           "Das Fenster wird kurz ganz maximiert und dann eingepasst.");

        _chkAskNewMonitors = Ui.Toggle();
        var askCard = Card(wide, Theme.Icons.Question, "Bei einem neuen breiten Monitor nachfragen",
            "Fragt beim ersten Anschließen, ob er als ein Bildschirm oder als zwei Bereiche behandelt werden soll.", _chkAskNewMonitors);
        askCard.SetDetails("Wird ein breiter Monitor zum ersten Mal angeschlossen, fragt die App, ob er als ein Bildschirm oder " +
                           "als zwei Bereiche behandelt werden soll – erst, wenn sich einige Sekunden nichts mehr an den Anzeigen " +
                           "ändert (zwei gleichzeitig angeschlossene Monitore kommen so in einer Frage), und bevor die Fenster " +
                           "angeordnet werden.");

        var recent = profiles.Recent().ToList();
        if (recent.Count > 0)
        {
            var monitorsCard = Card(wide, Theme.Icons.Monitor, "Zuletzt angeschlossene Monitore",
                "„Automatisch“ teilt nach der Einstellung oben (ab 2:1). Der Anteil links gilt für diesen Monitor.");
            foreach (var profile in recent)
            {
                string seen = profile.LastSeenUtc.ToLocalTime().ToString("d");
                var mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(3, 3, 6, 3) };
                mode.Items.AddRange(["Automatisch", "Ein Bildschirm", "Zwei Bereiche"]);
                mode.SelectedIndex = profile.Split switch { true => 2, false => 1, null => 0 };
                var percent = Number(MonitorSplit.MinPercent, MonitorSplit.MaxPercent, 5);
                percent.Value = (decimal)Math.Clamp(profile.LeftPercent ?? settings.SplitLeftPercent, MonitorSplit.MinPercent, MonitorSplit.MaxPercent);
                mode.SelectedIndexChanged += (_, _) => percent.Enabled = mode.SelectedIndex != 1;
                percent.Enabled = mode.SelectedIndex != 1;
                var row = monitorsCard.AddRow(profile.Name.Length > 0 ? profile.Name : profile.Key,
                    $"{profile.Resolution}, {seen}", mode, percent, Ui.Unit("%"));
                row.Title.Tag = L.NoTranslate;
                row.Description.Tag = L.NoTranslate;
                _monitorRows.Add((profile, mode, percent));
            }
        }

        Ui.AddRow(wide, Ui.Heading("Monitortrennlinie"));
        _chkSeparator = Ui.Toggle();
        var sepCard = Card(wide, Theme.Icons.Line, "Feine Linie zwischen den Monitoren anzeigen",
            "Zeigt bei mehreren Monitoren eine dünne Linie an der Grenze, damit man sieht, wo ein Bildschirm endet – " +
            "hilfreich z. B. bei einem geteilten Ultrawide-Monitor. Die Linie lässt Mausklicks durch und wird bei " +
            "Vollbildprogrammen ausgeblendet.", _chkSeparator);
        _btnSeparatorColor = new Button { Width = 64, Height = 28, FlatStyle = FlatStyle.Flat, Margin = new Padding(3) };
        _btnSeparatorColor.FlatAppearance.BorderColor = palette.ControlBorderBottom;
        _btnSeparatorColor.Click += (_, _) => PickSeparatorColor();
        _numSeparatorThickness = Number(1, 4);
        _numSeparatorOpacity = Number(10, 100, 10);
        _separatorRows.Add(sepCard.AddRow("Farbe", null, _btnSeparatorColor));
        _separatorRows.Add(sepCard.AddRow("Stärke", null, _numSeparatorThickness, Ui.Unit("px")));
        _separatorRows.Add(sepCard.AddRow("Deckkraft", null, _numSeparatorOpacity, Ui.Unit("%")));
        _chkSeparator.CheckedChanged += (_, _) => _separatorRows.ForEach(r => r.Enabled = _chkSeparator.Checked);
        Ui.AddFiller(wide);

        // ---------------- Feste Regeln ----------------
        var rulesPage = NewPage(scroll: false);
        _chkHotkey = Ui.Toggle();
        _txtHotkey = new TextBox { Width = 190, ReadOnly = true, Cursor = Cursors.Hand, Margin = new Padding(3, 3, 9, 3) };
        Card(rulesPage, Theme.Icons.Keyboard, "Tastenkürzel für das aktive Fenster",
            "In das Feld klicken und die Tastenkombination drücken (z. B. Strg + Alt + R). " +
            "Wendet eine passende feste Regel an, sonst wird das Fenster in den Arbeitsbereich eingepasst.", _txtHotkey, _chkHotkey);

        var rulesIntro = Ui.Text("Breite und Höhe beziehen sich auf den sichtbaren Fensterrahmen; % = Anteil am Arbeitsbereich " +
                                 "des Monitors. Passen mehrere Regeln, gewinnt die genaueste (bestimmtes Programm und Monitor vor „*“ " +
                                 "bzw. „Alle Monitore“).", hint: true);
        rulesIntro.Margin = new Padding(2, 14, 3, 4);
        Ui.AddRow(rulesPage, rulesIntro);
        _lblRulesModeHint = Ui.Text(string.Empty);
        _lblRulesModeHint.Tag = L.NoTranslate;
        _lblRulesModeHint.ForeColor = palette.Warning;
        _lblRulesModeHint.Margin = new Padding(2, 0, 3, 6);
        Ui.AddRow(rulesPage, _lblRulesModeHint);

        _rules = Ui.DetailsList();
        Ui.Column(_rules, "Programm", 150);
        Ui.Column(_rules, "Monitor", 230);
        Ui.Column(_rules, "Breite", 70, HorizontalAlignment.Right);
        Ui.Column(_rules, "Höhe", 70, HorizontalAlignment.Right);
        Ui.Column(_rules, "Einheit", 70);
        _rules.SelectedIndexChanged += (_, _) => UpdateRuleButtons();
        _rules.DoubleClick += (_, _) => EditSelectedRule();
        _rules.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) DeleteSelectedRule();
        };
        Ui.AddRow(rulesPage, ListCard(_rules), sizeType: SizeType.Percent, height: 100);

        _btnEdit = Ui.Button("Bearbeiten …", (_, _) => EditSelectedRule());
        _btnDelete = Ui.Button("Löschen", (_, _) => DeleteSelectedRule());
        var ruleButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        ruleButtons.Controls.AddRange([
            Ui.Button("Hinzufügen …", (_, _) => AddRule(), accent: true),
            _btnEdit,
            _btnDelete,
            Ui.Button("Aktuelles Fenster übernehmen …", (_, _) => AddRuleFromWindow()),
        ]);
        Ui.AddRow(rulesPage, ruleButtons);

        // ---------------- Ausschlussliste ----------------
        var exclPage = NewPage(scroll: false);
        var exclIntro = Ui.Text("Fenster dieser Programme werden nie angepasst (Prozessname, z. B. game.exe). " +
                                "Die Liste schlägt Programme vor, die gerade ein Fenster geöffnet haben.", hint: true);
        exclIntro.Margin = new Padding(2, 0, 3, 8);
        Ui.AddRow(exclPage, exclIntro);

        _cmbExclude = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 260 };
        _cmbExclude.Items.AddRange(Ui.RunningProcessNames());
        _cmbExclude.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                AddExcluded();
                e.SuppressKeyPress = true;
            }
        };
        Card(exclPage, Theme.Icons.Blocked, "Programm hinzufügen", null,
            _cmbExclude, Ui.Button("Hinzufügen", (_, _) => AddExcluded(), accent: true));

        _excluded = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, Sorted = true };
        _excluded.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete) RemoveExcluded();
        };
        var exclList = ListCard(_excluded);
        exclList.Margin = new Padding(0, 8, 0, 0);
        Ui.AddRow(exclPage, exclList, sizeType: SizeType.Percent, height: 100);
        var exclButtons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0) };
        exclButtons.Controls.Add(Ui.Button("Entfernen", (_, _) => RemoveExcluded()));
        Ui.AddRow(exclPage, exclButtons);

        // ---------------- Hintergrundbild ----------------
        _wallpaperPage = new WallpaperPage(settings.Wallpaper, monitors, ApplyWallpaperAsync, RestoreWallpaperAsync)
        {
            Margin = Padding.Empty,
        };

        // ---------------- System ----------------
        var system = NewPage();
        _chkAutostart = Ui.Toggle();
        _autostartCard = Card(system, Theme.Icons.Power, "Mit Windows starten", null, _chkAutostart);
        _chkVerbose = Ui.Toggle();
        Card(system, Theme.Icons.Document, "Ausführliches Log (auch ignorierte Fenster protokollieren)", null,
            Ui.Button("Log anzeigen …", (_, _) => showLog()), _chkVerbose);

        _chkUpdates = Ui.Toggle();
        var checkNow = Ui.Button("Jetzt suchen …", (_, _) => checkForUpdates(this));
        var updatesCard = Card(system, Theme.Icons.Update, "Einmal täglich nach Updates suchen",
            "Fragt bei GitHub nach der neuesten Version (es werden keine Daten über Sie gesendet). Bei einer " +
            "Installation für den eigenen Benutzer lässt sich das Update mit einem Klick installieren – die " +
            "Datei wird vorher anhand ihrer Prüfsumme kontrolliert.", checkNow, _chkUpdates);
        if (Updates.UpdateService.DisabledByPolicy)
        {
            _chkUpdates.Enabled = false;
            checkNow.Enabled = false;
            updatesCard.Title.Text = "Nach Updates suchen (von der Installation abgeschaltet)";
        }

        _cmbLanguage = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 230 };
        _cmbLanguage.Items.AddRange(["Automatisch (Windows-Sprache)", "Deutsch", "English"]);
        Card(system, Theme.Icons.Language, "Sprache", null, _cmbLanguage);

        var adminHint = Ui.Text(
            L.T("Hinweis: Fenster von Programmen, die mit Administratorrechten laufen, kann die App nur anpassen, " +
                "wenn sie selbst als Administrator gestartet wurde (Rechtsklick auf die EXE → „Als Administrator ausführen“).") + " " +
            L.T(AppInfo.IsElevated ? "Aktuell: läuft als Administrator." : "Aktuell: läuft ohne Administratorrechte."),
            hint: true);
        adminHint.Tag = L.NoTranslate;
        adminHint.Margin = new Padding(2, 14, 3, 3);
        Ui.AddRow(system, adminHint);
        Ui.AddFiller(system);

        // ---------------- Navigation und Rahmen ----------------
        AddPage(Theme.Icons.Settings, "Allgemein", general);
        AddPage(Theme.Icons.Monitor, "Breite Monitore", wide);
        AddPage(Theme.Icons.List, "Feste Regeln", rulesPage);
        AddPage(Theme.Icons.Blocked, "Ausschlussliste", exclPage);
        AddPage(Theme.Icons.Picture, "Hintergrundbild", _wallpaperPage);
        AddPage(Theme.Icons.System, "System", system);

        var nav = Ui.Table(1);
        nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        nav.Padding = new Padding(10, 4, 8, 0);
        _search = new SearchBox(L.T("Einstellung suchen")) { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(2, 0, 2, 14) };
        _search.Box.Tag = L.NoTranslate;
        _search.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Search(_search.Box.Text, keepFocus: false);
        };
        _search.Box.TextChanged += (_, _) =>
        {
            if (_search.Box.Text.Trim().Length >= 3) Search(_search.Box.Text, keepFocus: true);
        };
        Ui.AddRow(nav, _search);
        foreach (var (item, _, _) in _pages) Ui.AddRow(nav, item);
        Ui.AddFiller(nav);

        _pageTitle = Ui.PageTitle(string.Empty);
        _pageTitle.Tag = L.NoTranslate;
        _pageHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        foreach (var (_, _, page) in _pages)
        {
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            _pageHost.Controls.Add(page);
        }
        var content = Ui.Table(1);
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        content.Padding = new Padding(16, 0, 4, 0);
        Ui.AddRow(content, _pageTitle);
        Ui.AddRow(content, _pageHost, sizeType: SizeType.Percent, height: 100);

        // ---------------- Fußzeile ----------------
        var footer = new FooterPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(20, 12, 20, 12), AutoSize = true };
        var footerTable = Ui.Table(2);
        footerTable.AutoSize = true;
        footerTable.Dock = DockStyle.Fill;
        footerTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footerTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var version = Ui.Text(L.F("Version {0}", AppInfo.Version), hint: true);
        version.Tag = L.NoTranslate;
        version.Anchor = AnchorStyles.Left;
        version.Margin = new Padding(0, 4, 12, 4);
        var leftInfo = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Left };
        leftInfo.Controls.Add(version);
        var logLink = new LinkLabel { Text = "Log anzeigen …", AutoSize = true, Margin = new Padding(3, 4, 12, 4) };
        logLink.LinkClicked += (_, _) => showLog();
        leftInfo.Controls.Add(logLink);
        var projectLink = new LinkLabel
        {
            Text = "MIT-Lizenz · GitHub",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(3, 4, 3, 4),
        };
        projectLink.LinkClicked += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(AppInfo.ProjectUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logging.Log.Error("Projektseite konnte nicht geöffnet werden", ex);
            }
        };
        leftInfo.Controls.Add(projectLink);
        footerTable.Controls.Add(leftInfo, 0, 0);
        // Windows-üblich: OK = übernehmen und schließen, Abbrechen = verwerfen, Übernehmen = übernehmen, Fenster bleibt offen.
        var ok = Ui.Button("OK", (_, _) => Save(), accent: true);
        ok.MinimumSize = new Size(100, 0);
        var cancel = Ui.Button("Abbrechen", (_, _) => Close());
        cancel.MinimumSize = new Size(100, 0);
        var applyButton = Ui.Button("Übernehmen", (_, _) =>
        {
            // Sprache geändert: Fenster in der neuen Sprache neu öffnen.
            if (SaveSettings() && _settings.Language != _initialLanguage) _reopen();
        });
        applyButton.MinimumSize = new Size(100, 0);
        footerTable.Controls.Add(Ui.ButtonRow(applyButton, cancel, ok), 1, 0);
        footer.Controls.Add(footerTable);

        var root = Ui.Table(2);
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 270));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowCount = 2;
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Padding = new Padding(0, 8, 0, 0);
        root.Controls.Add(nav, 0, 0);
        root.Controls.Add(content, 1, 0);
        root.Controls.Add(footer, 0, 1);
        root.SetColumnSpan(footer, 2);

        CancelButton = cancel;
        Controls.Add(root);
        ShowPage(0);
        ActiveControl = _pages[0].Item; // nicht das Suchfeld, sonst ist dessen Hinweistext unsichtbar
        Theme.ApplyForm(this);
        ResumeLayout(true);

        // Hotkey-Erfassung
        _txtHotkey.PreviewKeyDown += (_, e) => e.IsInputKey = e.KeyCode is not (Keys.Tab or Keys.Escape);
        _txtHotkey.KeyDown += OnHotkeyKeyDown;
        _txtHotkey.KeyUp += (_, _) => ShowHotkey();
        _txtHotkey.Leave += (_, _) => ShowHotkey();

        _cmbMode.SelectedIndexChanged += (_, _) => UpdateModeDependentControls();
        _chkFallback.CheckedChanged += (_, _) => UpdateModeDependentControls();
        _chkKeepAspect.CheckedChanged += (_, _) => UpdateModeDependentControls();
        _chkSplit.CheckedChanged += (_, _) => UpdateModeDependentControls();
        _chkHotkey.CheckedChanged += (_, _) => _txtHotkey.Enabled = _chkHotkey.Checked;

        LoadValues();
        L.Translate(this);
        Load += (_, _) => Ui.ScaleColumns(_rules);
    }

    private bool RulesMode => _cmbMode.SelectedIndex == 1;

    // ---------------- Aufbau: Seiten, Karten, Navigation ----------------

    /// <summary>Neue Seite: Karten untereinander, bei Bedarf mit Bildlaufleiste.</summary>
    private TableLayoutPanel NewPage(bool scroll = true)
    {
        var page = Ui.Table(1);
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.AutoScroll = scroll;
        page.Padding = new Padding(0, 0, 12, 12);
        return page;
    }

    private static NumericUpDown Number(int min, int max, int increment = 1) => new()
    {
        Width = 72,
        Minimum = min,
        Maximum = max,
        Increment = increment,
        TextAlign = HorizontalAlignment.Right,
        Margin = new Padding(3, 3, 4, 3),
    };

    private SettingsCard Card(TableLayoutPanel page, string icon, string title, string? description, params Control[] actions)
    {
        var card = new SettingsCard(icon, title, description, actions);
        Ui.AddRow(page, card);
        _cards.Add((card, page));
        return card;
    }

    /// <summary>Liste in einem Kartenrahmen (Feste Regeln, Ausschlussliste).</summary>
    private static Control ListCard(Control list)
    {
        var card = new SettingsCard(null, string.Empty, null) { Padding = new Padding(6), Dock = DockStyle.Fill, AutoSize = false };
        card.Title.Visible = false;
        card.Actions.Visible = false;
        card.RowStyles[0] = new RowStyle(SizeType.Absolute, 0);
        card.RowStyles[1] = new RowStyle(SizeType.Absolute, 0);
        card.RowCount = 3;
        card.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        list.Dock = DockStyle.Fill;
        list.Margin = Padding.Empty;
        card.Controls.Add(list, 0, 2);
        card.SetColumnSpan(list, 3);
        return card;
    }

    private void AddPage(string icon, string title, Control page)
    {
        var item = new NavItem(icon, L.T(title));
        int index = _pages.Count;
        item.Click += (_, _) => ShowPage(index);
        _pages.Add((item, L.T(title), page));
    }

    private void ShowPage(int index)
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            var (item, title, page) = _pages[i];
            item.Selected = i == index;
            if (i == index)
            {
                _pageTitle.Text = title;
                page.Visible = true;
                page.BringToFront();
            }
        }
        for (int i = 0; i < _pages.Count; i++)
            if (i != index) _pages[i].Page.Visible = false;
    }

    /// <summary>Springt zur ersten Karte, deren Texte den Suchbegriff enthalten.</summary>
    private void Search(string text, bool keepFocus)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        var hit = _cards.FirstOrDefault(c => c.Card.SearchText.Contains(text, StringComparison.CurrentCultureIgnoreCase));
        if (hit.Card == null) return;
        int index = _pages.FindIndex(p => ReferenceEquals(p.Page, hit.Page));
        if (index < 0) return;
        ShowPage(index);
        if (hit.Page is ScrollableControl scroll) scroll.ScrollControlIntoView(hit.Card);
        if (!keepFocus) hit.Card.SelectNextControl(hit.Card, true, true, true, false);
    }

    /// <summary>Fußzeile mit eigener Hintergrundfarbe und Trennlinie oben.</summary>
    private sealed class FooterPanel : Panel
    {
        public FooterPanel()
        {
            BackColor = Theme.Current.Footer;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var pen = new Pen(Theme.Current.Divider);
            e.Graphics.DrawLine(pen, 0, 0, Width, 0);
        }
    }

    private void LoadValues()
    {
        _chkEnabled.Checked = _settings.Enabled;
        _cmbMode.SelectedIndex = _settings.Mode == ResizeMode.FixedRules ? 1 : 0;
        _numHeightScaling.Value = Math.Clamp(_settings.PercentHeightScaling, 0, 100);
        _chkKeepAspect.Checked = _settings.PercentKeepAspectRatio;
        _chkFallback.Checked = _settings.PercentFallbackWithoutRule;
        _chkKeepDrop.Checked = _settings.KeepDropPositionOnDrag;
        _chkFullHeight.Checked = _settings.TreatFullHeightAsSnapped;
        _chkRestoreLayout.Checked = _settings.RestoreLayoutPerConfiguration;
        _chkSplit.Checked = _settings.SplitWideMonitors;
        _numSplitPercent.Value = Math.Clamp(_settings.SplitLeftPercent, MonitorSplit.MinPercent, MonitorSplit.MaxPercent);
        _chkMaximizeToArea.Checked = _settings.MaximizeToSplitArea;
        _chkAskNewMonitors.Checked = _settings.AskForNewMonitors;
        _chkSeparator.Checked = _settings.Separator.Enabled;
        _separatorRows.ForEach(r => r.Enabled = _settings.Separator.Enabled);
        _separatorColor = _settings.Separator.GetColor();
        _btnSeparatorColor.BackColor = _separatorColor;
        _numSeparatorThickness.Value = _settings.Separator.Thickness;
        _numSeparatorOpacity.Value = _settings.Separator.OpacityPercent;
        _chkAfterDisplayChange.Checked = _settings.AdjustAfterDisplayChange;
        _numDisplayDelay.Value = Math.Clamp(_settings.DisplayChangeDelaySeconds, 2, 60);
        _numDisplayDelay.Enabled = _chkAfterDisplayChange.Checked;
        _chkAfterDisplayChange.CheckedChanged += (_, _) => _numDisplayDelay.Enabled = _chkAfterDisplayChange.Checked;
        _chkHotkey.Checked = _settings.HotkeyEnabled;
        _txtHotkey.Enabled = _settings.HotkeyEnabled;
        ShowHotkey();
        if (Autostart.IsEnabledForAllUsers())
        {
            // Von der Installation pro Rechner eingerichtet (HKLM) – hier nicht änderbar.
            _chkAutostart.Checked = true;
            _chkAutostart.Enabled = false;
            _autostartCard.Description.Text = "Von der Installation für alle Benutzer eingerichtet.";
            _autostartCard.Description.Visible = true;
        }
        else
        {
            _chkAutostart.Checked = Autostart.IsEnabled();
        }
        _chkVerbose.Checked = _settings.VerboseLog;
        _chkUpdates.Checked = _settings.CheckForUpdates && !Updates.UpdateService.DisabledByPolicy;
        _cmbLanguage.SelectedIndex = _settings.Language switch { "de" => 1, "en" => 2, _ => 0 };

        FillRules();
        foreach (var p in _settings.ExcludedProcesses) _excluded.Items.Add(p);
        UpdateModeDependentControls();
    }

    private void UpdateModeDependentControls()
    {
        _fallbackRow.Enabled = RulesMode;
        // Gilt für den Prozentual-Modus und für die prozentuale Anpassung ohne passende Regel.
        _aspectRow.Enabled = !RulesMode || _chkFallback.Checked;
        _heightRow.Enabled = _aspectRow.Enabled && !_chkKeepAspect.Checked;
        _splitRow.Enabled = _chkSplit.Checked;
        _lblRulesModeHint.Text = RulesMode
            ? string.Empty
            : L.T("Modus ist „Prozentual“: Die Regeln werden derzeit nur für das Tastenkürzel verwendet.");
        _lblRulesModeHint.Visible = !RulesMode;
    }

    // ---------------- Tastenkürzel ----------------

    private void OnHotkeyKeyDown(object? sender, KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;

        if (e.KeyCode is Keys.Back or Keys.Delete && e.Modifiers == Keys.None)
        {
            _hotkey = Keys.None;
            ShowHotkey();
            return;
        }

        if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
        {
            _txtHotkey.Text = HotkeyManager.Format(e.Modifiers) + " + …";
            return;
        }

        Keys combo = e.KeyCode | e.Modifiers;
        if (!HotkeyManager.IsValid(combo))
        {
            _txtHotkey.Text = L.T("Mit Strg, Alt oder Umschalt kombinieren");
            return;
        }

        _hotkey = combo;
        ShowHotkey();
    }

    private void ShowHotkey() => _txtHotkey.Text = HotkeyManager.IsValid(_hotkey) ? HotkeyManager.Format(_hotkey) : L.T("(keins)");

    private void PickSeparatorColor()
    {
        using var dlg = new ColorDialog { Color = _separatorColor, FullOpen = true, AnyColor = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _separatorColor = dlg.Color;
        _btnSeparatorColor.BackColor = _separatorColor;
    }

    // ---------------- Regeln ----------------

    private void FillRules()
    {
        var monitors = _monitors.GetAll();
        _rules.BeginUpdate();
        try
        {
            _rules.Items.Clear();
            foreach (var rule in _settings.Rules)
            {
                bool connected = rule.IsAnyMonitor || monitors.Any(m =>
                    string.Equals(m.DeviceId, rule.MonitorId, StringComparison.OrdinalIgnoreCase) ||
                    (m.ModelKey.Length > 0 && m.ModelKey == MonitorDescriptor.ExtractModelKey(rule.MonitorId)));

                var item = new ListViewItem([
                    rule.ProcessName,
                    L.T(rule.MonitorText) + (connected ? string.Empty : L.T(" (nicht verbunden)")),
                    rule.Width.ToString(rule.Unit == SizeUnit.Percent ? "0.#" : "0"),
                    rule.Height.ToString(rule.Unit == SizeUnit.Percent ? "0.#" : "0"),
                    rule.UnitText,
                ])
                {
                    Tag = rule,
                };
                if (!connected) item.ForeColor = SystemColors.GrayText;
                _rules.Items.Add(item);
            }
        }
        finally
        {
            _rules.EndUpdate();
        }
        UpdateRuleButtons();
    }

    private FixedRule? SelectedRule => _rules.SelectedItems.Count == 1 ? _rules.SelectedItems[0].Tag as FixedRule : null;

    private void UpdateRuleButtons()
    {
        _btnEdit.Enabled = SelectedRule != null;
        _btnDelete.Enabled = SelectedRule != null;
    }

    private void AddRule()
    {
        var monitors = _monitors.GetAll();
        var template = new FixedRule { ProcessName = string.Empty, MonitorId = FixedRule.Any, Width = 60, Height = 70 };
        using var dlg = new RuleEditDialog(template, monitors, "Neue Regel");
        if (dlg.ShowDialog(this) == DialogResult.OK) InsertRule(dlg.GetRule(), replace: null);
    }

    private void AddRuleFromWindow()
    {
        using var picker = new WindowPickerDialog(_monitors);
        if (picker.ShowDialog(this) != DialogResult.OK || picker.GetSelection() is not { } sel) return;

        var work = sel.Monitor.WorkArea;
        var rule = new FixedRule
        {
            ProcessName = sel.Window.ProcessName,
            MonitorId = sel.Monitor.DeviceId,
            MonitorName = sel.Monitor.DisplayName,
            Unit = SizeUnit.Percent,
            Width = Math.Round(100.0 * sel.Window.FrameRect.Width / work.Width, 1),
            Height = Math.Round(100.0 * sel.Window.FrameRect.Height / work.Height, 1),
        };
        rule.Normalize();

        using var dlg = new RuleEditDialog(rule, _monitors.GetAll(), "Neue Regel aus Fenster");
        if (dlg.ShowDialog(this) == DialogResult.OK) InsertRule(dlg.GetRule(), replace: null);
    }

    private void EditSelectedRule()
    {
        if (SelectedRule is not { } rule) return;
        using var dlg = new RuleEditDialog(rule, _monitors.GetAll(), "Regel bearbeiten");
        if (dlg.ShowDialog(this) == DialogResult.OK) InsertRule(dlg.GetRule(), replace: rule);
    }

    private void InsertRule(FixedRule rule, FixedRule? replace)
    {
        var duplicate = _settings.Rules.FirstOrDefault(r => !ReferenceEquals(r, replace) &&
            string.Equals(r.ProcessName, rule.ProcessName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(r.MonitorId, rule.MonitorId, StringComparison.OrdinalIgnoreCase));

        if (duplicate != null)
        {
            var answer = MessageBox.Show(this,
                L.F("Für {0} auf „{1}“ gibt es schon eine Regel. Ersetzen?", rule.ProcessName, L.T(rule.MonitorText)),
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
            _settings.Rules.Remove(duplicate);
        }

        int index = replace != null ? _settings.Rules.IndexOf(replace) : -1;
        if (index >= 0)
            _settings.Rules[index] = rule;
        else
            _settings.Rules.Add(rule);

        FillRules();
        foreach (ListViewItem item in _rules.Items)
        {
            if (ReferenceEquals(item.Tag, rule))
            {
                item.Selected = true;
                item.EnsureVisible();
            }
        }
    }

    private void DeleteSelectedRule()
    {
        if (SelectedRule is not { } rule) return;
        var answer = MessageBox.Show(this, L.F("Regel für {0} auf „{1}“ löschen?", rule.ProcessName, L.T(rule.MonitorText)),
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) return;
        _settings.Rules.Remove(rule);
        FillRules();
    }

    // ---------------- Ausschlussliste ----------------

    private void AddExcluded()
    {
        string name = AppSettings.NormalizeProcessName(_cmbExclude.Text);
        if (name.Length == 0 || name == FixedRule.Any) return;
        if (!_excluded.Items.Cast<string>().Contains(name, StringComparer.OrdinalIgnoreCase))
            _excluded.Items.Add(name);
        _cmbExclude.Text = string.Empty;
    }

    private void RemoveExcluded()
    {
        if (_excluded.SelectedItem != null) _excluded.Items.Remove(_excluded.SelectedItem);
    }

    // ---------------- Speichern ----------------

    private void Save()
    {
        if (SaveSettings()) Close();
    }

    /// <summary>Übernimmt und speichert alle Eingaben. Rückgabe: true ohne Probleme.</summary>
    private bool SaveSettings()
    {
        if (_chkHotkey.Checked && !HotkeyManager.IsValid(_hotkey))
        {
            MessageBox.Show(this, L.T("Bitte eine Tastenkombination festlegen oder das Tastenkürzel ausschalten."), Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            _txtHotkey.Focus();
            return false;
        }

        // Noch nicht hinzugefügten Eintrag im Ausschlussfeld mitnehmen.
        if (!string.IsNullOrWhiteSpace(_cmbExclude.Text)) AddExcluded();

        _settings.Enabled = _chkEnabled.Checked;
        _settings.Mode = RulesMode ? ResizeMode.FixedRules : ResizeMode.Percent;
        _settings.PercentHeightScaling = (int)_numHeightScaling.Value;
        _settings.PercentKeepAspectRatio = _chkKeepAspect.Checked;
        _settings.PercentFallbackWithoutRule = _chkFallback.Checked;
        _settings.KeepDropPositionOnDrag = _chkKeepDrop.Checked;
        _settings.TreatFullHeightAsSnapped = _chkFullHeight.Checked;
        _settings.RestoreLayoutPerConfiguration = _chkRestoreLayout.Checked;
        _settings.SplitWideMonitors = _chkSplit.Checked;
        _settings.SplitLeftPercent = (int)_numSplitPercent.Value;
        _settings.MaximizeToSplitArea = _chkMaximizeToArea.Checked;
        _settings.AskForNewMonitors = _chkAskNewMonitors.Checked;
        foreach (var (profile, mode, percent) in _monitorRows)
        {
            bool? split = mode.SelectedIndex switch { 2 => true, 1 => false, _ => null };
            double? leftPercent = mode.SelectedIndex == 1 ? profile.LeftPercent : (double)percent.Value;
            // Nur geänderte Monitore speichern (sonst würde "automatisch" ohne Zutun als Entscheidung gelten).
            bool percentChanged = leftPercent is { } lp && Math.Abs(lp - (profile.LeftPercent ?? _settings.SplitLeftPercent)) >= 0.5;
            if (split != profile.Split || percentChanged) _profiles.SetChoice(profile.Key, split, leftPercent);
        }
        _settings.Separator.Enabled = _chkSeparator.Checked;
        _settings.Separator.Color = SeparatorSettings.ToHex(_separatorColor);
        _settings.Separator.Thickness = (int)_numSeparatorThickness.Value;
        _settings.Separator.OpacityPercent = (int)_numSeparatorOpacity.Value;
        _settings.AdjustAfterDisplayChange = _chkAfterDisplayChange.Checked;
        _settings.DisplayChangeDelaySeconds = (int)_numDisplayDelay.Value;
        _settings.HotkeyEnabled = _chkHotkey.Checked;
        if (HotkeyManager.IsValid(_hotkey)) _settings.Hotkey = _hotkey;
        _settings.VerboseLog = _chkVerbose.Checked;
        if (_chkUpdates.Enabled) _settings.CheckForUpdates = _chkUpdates.Checked;
        _settings.Language = _cmbLanguage.SelectedIndex switch { 1 => "de", 2 => "en", _ => "auto" };
        _settings.ExcludedProcesses = _excluded.Items.Cast<string>().ToList();
        _wallpaperPage.SaveTo(_settings.Wallpaper);

        var problems = new List<string>();
        if (_chkAutostart.Enabled && !Autostart.SetEnabled(_chkAutostart.Checked))
            problems.Add(L.T("Der Autostart-Eintrag konnte nicht geändert werden (Details im Log)."));

        string? applyError = _apply(_settings.Clone());
        if (applyError != null) problems.Add(applyError);

        if (problems.Count > 0)
        {
            MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, problems), Text,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false; // Fenster offen lassen, damit man korrigieren kann – gespeichert ist trotzdem.
        }
        return true;
    }

    // ---------------- Hintergrundbild ----------------

    private async Task ApplyWallpaperAsync()
    {
        _wallpaperPage.SaveTo(_settings.Wallpaper);
        if (!_settings.Wallpaper.IsConfigured || !File.Exists(_settings.Wallpaper.SourceImage))
        {
            MessageBox.Show(this, L.T("Bitte zuerst eine vorhandene Bilddatei auswählen."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        SaveSettings();

        _wallpaperPage.SetStatus(L.T("Hintergrundbild wird erstellt …"));
        try
        {
            _wallpaperPage.SetStatus(await _wallpaper.ApplyNowAsync(_settings.Wallpaper.Clone()));
        }
        catch (Exception ex)
        {
            Logging.Log.Error("Hintergrundbild konnte nicht gesetzt werden", ex);
            _wallpaperPage.SetStatus(L.F("Hintergrundbild konnte nicht gesetzt werden: {0}", ex.Message));
        }
    }

    private Task RestoreWallpaperAsync()
    {
        try
        {
            // Automatik aus, sonst würde das gespannte Bild bei der nächsten Anzeigeänderung wieder gesetzt.
            _wallpaperPage.SetAutoUpdate(false);
            _wallpaperPage.SaveTo(_settings.Wallpaper);
            SaveSettings();

            bool restored = WallpaperSetter.RestoreBackup();
            WallpaperService.ForgetLastApplied();
            _wallpaperPage.SetStatus(restored
                ? L.T("Vorheriges Hintergrundbild wiederhergestellt. Die automatische Aktualisierung wurde ausgeschaltet.")
                : L.T("Es ist kein gesichertes Hintergrundbild vorhanden."));
        }
        catch (Exception ex)
        {
            Logging.Log.Error("Hintergrundbild konnte nicht wiederhergestellt werden", ex);
            _wallpaperPage.SetStatus(L.F("Wiederherstellen fehlgeschlagen: {0}", ex.Message));
        }
        return Task.CompletedTask;
    }
}
