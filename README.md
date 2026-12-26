# LSM Display Resizer

[![Build](https://github.com/nes19233/LSMDisplayResizer/actions/workflows/build.yml/badge.svg)](https://github.com/nes19233/LSMDisplayResizer/actions/workflows/build.yml)
[![Lizenz: MIT](https://img.shields.io/badge/Lizenz-MIT-blue.svg)](LICENSE)

**Deutsch** | [English](README.en.md)

Kostenlose, quelloffene Windows-Tray-App, die die **Fenstergröße automatisch an den Zielmonitor anpasst**, sobald ein Fenster
auf einen anderen Monitor verschoben wird.

Hintergrund: Bei Monitoren mit unterschiedlicher Auflösung oder Skalierung wirkt ein Fenster nach dem Verschieben
oft zu groß oder zu klein und muss jedes Mal von Hand neu aufgezogen werden. LSM Display Resizer übernimmt das.

## Was die App macht

- Läuft unauffällig im Infobereich (Symbol unten rechts), ohne Fenster beim Start.
- Erkennt, wenn ein Fenster auf einem anderen Monitor landet:
  - beim Ziehen mit der Maus (nach dem Loslassen),
  - per **Win + Umschalt + Pfeil** oder wenn ein Programm sein Fenster selbst verschiebt.
- Passt dann Größe (und ggf. Position) an – nach einem von zwei Modi:

| Modus | Verhalten |
|---|---|
| **Prozentual** (Standard) | Größe und Position werden relativ zum Arbeitsbereich (Bildschirm ohne Taskleiste) übertragen. Standardmäßig behält das Fenster sein **Seitenverhältnis**: Die Breite behält ihren Anteil an der Bildschirmbreite (60 % auf Monitor A → 60 % auf Monitor B), die Höhe folgt der Form des Fensters. Ist der neue Bildschirm dafür nicht hoch genug, wird das Fenster mit gleicher Form kleiner; zurück auf dem größeren bekommt es seine alte Größe wieder (solange du sie nicht selbst änderst). Hin und zurück ergibt wieder die Ausgangsgröße. Ohne diese Option: Breite wie oben, die Höhe gedämpft (einstellbar, Standard 67 %: etwa zwei Drittel der Änderung; unterschiedliche Skalierung wird berücksichtigt). |
| **Feste Regeln** | Pro Programm (Prozessname) und Monitor wird eine Zielgröße festgelegt, wahlweise in Prozent des Arbeitsbereichs oder in Pixeln. Optional werden Fenster ohne Regel prozentual angepasst. |

Außerdem:

- Die App merkt sich die **letzte normale Größe** jedes Fensters. Wird ein Fenster maximiert, so auf einen anderen
  Monitor verschoben und erst dort verkleinert, wird diese gemerkte Größe auf den neuen Monitor umgerechnet. Hat die App
  das Fenster nie normal gesehen (z. B. maximiert oder minimiert geöffnet), fragt sie die normale Größe bei Windows ab.
  Ist ein wiederhergestelltes Fenster trotzdem größer als der Bildschirm, wird es mit gleicher Form eingepasst.
- Das Fenster wird immer **vollständig im Arbeitsbereich** des Zielmonitors gehalten.
- **Angedockte Fenster** (Windows-Andocken: Win + Pfeil links/rechts, an den Rand ziehen oder das Andock-Layout an der
  Maximieren-Schaltfläche) merkt sich die App immer – samt Bereich (z. B. linke Hälfte, rechtes oberes Viertel) und auch,
  während sie minimiert sind (Windows meldet ein minimiertes angedocktes Fenster nicht als angedockt). Nach einem
  Monitorwechsel kommen sie wieder an diese Stelle. Zieht man ein angedocktes Fenster heraus, gibt Windows ihm seine Größe
  von vorher zurück – auch auf einem ganz anderen Monitor; die App rechnet sie auf den Monitor um, auf dem es landet.
- **Breite Monitore** (ab 2:1, z. B. 3440 × 1440) behandelt die App standardmäßig wie zwei Monitore, aufgeteilt 50 : 50
  (einstellbar, 20–80 %). Fenster werden auf einen Bereich umgerechnet statt auf die ganze Breite: 60 % der Laptopbreite
  werden 60 % eines Bereichs, nicht 60 % von 3440 Pixeln. Die Bereiche tragen dieselben Kennungen wie die beiden Hälften
  desselben Monitors im **Bild-neben-Bild-Modus** – beim Umschalten bleibt jedes Fenster auf seiner Hälfte: Freie Fenster
  behalten Größe und Lage, auf einer Hälfte maximierte werden im entsprechenden Bereich angedockt, und ein Fenster, das
  einen Bereich ganz ausfüllt, wird nach dem Zurückschalten auf seiner Hälfte maximiert. Ein Fenster, das breiter als ein
  Bereich ist, bezieht sich auf den ganzen Monitor. Verschiebt man in Windows den **Teiler** zwischen zwei nebeneinander
  angedockten Fenstern (z. B. auf 60 : 40), folgt die Teilung des Monitors diesem Teiler und wird je Monitor gemerkt.
- **Neuer breiter Monitor:** Wird ein Monitor ab 2:1 zum ersten Mal angeschlossen, **fragt die App**, ob er als ein
  Bildschirm oder als zwei Bereiche (mit welchem Anteil links) behandelt werden soll. Gefragt wird erst, wenn sich einige
  Sekunden nichts mehr an den Anzeigen ändert – zwei gleichzeitig angeschlossene Monitore, die Windows kurz nacheinander
  meldet, kommen so in einer Frage. Nach einer Anzeigeänderung ordnet die App die Fenster erst nach der Antwort an
  (spätestens nach 2 Minuten automatisch). Normale Monitore (Laptop, 16:9) lösen keine Frage aus. Unter Einstellungen →
  Allgemein stehen die **letzten 5 angeschlossenen Monitore** mit der Wahl *Automatisch / Ein Bildschirm / Zwei Bereiche*
  und dem Anteil links; die Frage lässt sich dort abschalten.
- Optional (standardmäßig aus): **Maximieren füllt nur den Bereich** unter dem Mauszeiger – über die Schaltfläche wie
  per Doppelklick auf die Titelleiste. Noch einmal maximieren oder dabei Umschalt halten ergibt den ganzen Monitor.
  Windows kennt die Bereiche nicht; das Fenster wird kurz ganz maximiert und dann eingepasst. Ein so eingepasstes Fenster
  ist für Windows ein normales Fenster: Zieht man es heraus, setzt die App die Größe von vorher (umgerechnet) zurück.
- **Grundregel beim Monitorwechsel:** Es zählt immer der letzte Zustand des Fensters.
  - *Frei* (nicht maximiert, nicht angedockt): wird proportional umgerechnet und bleibt frei.
  - *Maximiert* auf einem normalen Monitor: auf einem geteilten breiten Monitor füllt es einen Bereich aus („quasi
    maximiert“) – den, in dem es zuletzt auf diesem Monitor war; ohne Teilung bleibt es maximiert.
  - *Einen Bereich ausfüllend* auf dem breiten Monitor: auf einem normalen Monitor (z. B. dem Laptop) maximiert.
  - Wird es danach verkleinert bzw. herausgezogen, gilt die letzte freie Größe, umgerechnet auf den aktuellen Monitor.
    Als frei zählt nur, was weder maximiert noch angedockt noch bildschirmfüllend war. Hauptfenster und andere Fenster
    eines Programms (z. B. Outlook und einzelne Mails) behalten je ihre eigene freie Größe.
  - *Bildschirmfüllend*, ohne maximiert oder angedockt zu sein (so gehen manche Programme auf): füllt auch den neuen
    Monitor bzw. Bereich aus.
- Von der App angedockte Fenster bleiben angedockt, bis man sie selbst mit der Maus verschiebt oder am Rand zieht –
  verändert ein Programm seine Größe von sich aus, wird das nie als freie Größe gemerkt.
- **Angedockt wird aufs Pixel genau**, wie Windows es tut: Der linke Bereich endet, wo der rechte beginnt, dazwischen
  schimmern nur die feinen, halb durchsichtigen Fensterränder. Liegt ein Fenster ein paar Pixel daneben (Chrome z. B.
  wächst nach dem Andocken gern um 2–5 Pixel und ragt dann über die Mitte), rückt die App es sofort wieder gerade –
  spätestens, wenn man es nach vorn holt. Das gilt auch für Programme, die mit ihrer angedockten Größe wieder aufgehen
  und für offene Fenster beim Start der App.
  Verändert ein Programm sich jedes Mal gleich wieder, gibt die App nach drei Versuchen für fünf Minuten auf; lässt es
  die genaue Größe gar nicht zu (Mindestgröße), bleibt es am äußeren Bildschirmrand bündig.
- **Frei ist ein Fenster nur, wenn es deutlich von den Rändern entfernt liegt.** Füllt es mindestens 85 % der Breite und
  85 % der Höhe seines Bildschirms bzw. Bereichs, behandelt die App es wie ein maximiertes: Auf einem geteilten Monitor
  dockt sie es genau in seinen Bereich an, sonst maximiert sie es. Das gilt auch für selbst am Rand gezogene Größen; nur ein
  bewusst über den Bereich hinaus gezogenes Fenster bleibt so breit. Umgekehrt wird ein freies Fenster beim Wechsel auf
  einen kleineren Monitor so weit verkleinert (mit gleicher Form), dass es dort deutlich frei steht – zurück auf dem
  größeren bekommt es seine alte Größe wieder. Dialoge ohne Maximieren-Schaltfläche werden nie vergrößert.
- Windows' eigenes Andocken lässt sich nicht aus einem Programm heraus auslösen, dafür gibt es keine Schnittstelle. Bliebe
  nur, Maus oder Tastatur nachzuahmen: Das nähme dem Benutzer den Mauszeiger weg, träfe nur das Fenster im Vordergrund, und
  Tastendrücke könnten beim Tippen im falschen Fenster landen. Deshalb setzt die App die Fenster selbst in den Bereich.
- **Gemerkte Fensteranordnung zurücksetzen** (Rechtsklick auf das Symbol oder Einstellungen → Allgemein): löscht alles
  Gemerkte und merkt sich die aktuelle Anordnung der offenen Fenster neu – z. B. wenn sich falsche Größen festgesetzt haben.
  Der vorherige Stand bleibt als `windows.json.bak`.
- Die unsichtbaren Fensterränder von Windows 10/11 werden herausgerechnet – Größen beziehen sich auf den sichtbaren Rahmen.
- Die App ist Per-Monitor-DPI-aware (V2), alle Größen sind echte Pixel.
- Monitore werden über ihre Geräte-ID wiedererkannt (nicht nur über „DISPLAY1“). Wird ein Monitor an einen anderen
  Anschluss gesteckt, greifen Regeln für dasselbe Monitormodell weiterhin.

### Diese Fenster werden nie angepasst

- maximierte, minimierte und angedockte Fenster (angedockte werden nur genau an ihren Bereich gesetzt, siehe oben)
- Fenster, die die **volle Bildschirmhöhe** nutzen: Windows zieht angedockte Fenster (z. B. linke Bildschirmhälfte)
  oft nur auf volle Höhe, statt sie zu maximieren. Sie werden wie maximierte behandelt – ihre Größe wird nicht gemerkt,
  es gilt weiter die letzte normale Größe (abschaltbar unter Allgemein → Verhalten)
- Vollbild-Fenster (z. B. Spiele, Videos)
- unsichtbare oder verborgene („cloaked“) Fenster, Tool-Fenster, Kind-Fenster, Fenster ohne Rahmen oder mit fester Größe
- Fenster der Windows-Shell (Taskleiste, Desktop …) und die eigenen Fenster der App
- Programme auf der **Ausschlussliste** (z. B. `game.exe`)

## Installation

Unter [Releases](../../releases) gibt es zwei Varianten. Voraussetzung jeweils Windows 10 oder 11, 64 Bit; eine
.NET-Installation ist nicht nötig.

| Datei | Wofür |
|---|---|
| `LSMDisplayResizer-x.y.z-win-x64-de.msi` | **Empfohlen.** Installer (deutsch) mit Startmenü-Eintrag, Autostart, Eintrag unter „Apps“ und Updates |
| `LSMDisplayResizer-x.y.z-win-x64-en.msi` | Derselbe Installer auf Englisch |
| `LSMDisplayResizer-x.y.z-win-x64.exe` | Portable Einzeldatei ohne Installation |

### MSI (empfohlen)

**Doppelklick** installiert für den angemeldeten Benutzer nach `%LocalAppData%\Programs\LSM Display Resizer\` –
**ohne Administratorrechte**. Der Installer richtet Startmenü-Verknüpfung und Autostart ein und bietet am Ende an,
die App gleich zu starten.

- **Update:** Die App sucht einmal täglich bei GitHub nach einer neuen Version und meldet sich im Infobereich. Ein Klick
  auf „Jetzt aktualisieren“ lädt das MSI, prüft es anhand der SHA-256-Prüfsumme aus dem Release, installiert es und
  startet die App neu – ohne Adminrechte, Einstellungen bleiben. Manuell: Tray-Menü → **Nach Updates suchen …**, oder
  einfach ein neueres MSI installieren.
- **Deinstallieren:** Einstellungen → Apps → „LSM Display Resizer“. Einstellungen und Log in `%AppData%` bleiben erhalten.

**Für alle Benutzer / IT-Verteilung** (mit Administratorrechten, z. B. per Intune, SCCM oder Skript):

```powershell
msiexec /i LSMDisplayResizer-x.y.z-win-x64-de.msi ALLUSERS=1 /qn               # nach C:\Program Files, Autostart für alle
msiexec /i LSMDisplayResizer-x.y.z-win-x64-de.msi ALLUSERS=1 AUTOSTART=0 /qn   # dasselbe ohne Autostart
msiexec /i LSMDisplayResizer-x.y.z-win-x64-de.msi ALLUSERS=1 UPDATECHECK=0 /qn # ohne Update-Prüfung
msiexec /i LSMDisplayResizer-x.y.z-win-x64-de.msi /qn                          # still, nur aktueller Benutzer
msiexec /x LSMDisplayResizer-x.y.z-win-x64-de.msi /qn                          # deinstallieren
```

Auch bei der Installation für alle Benutzer läuft die App selbst im Benutzerkontext (ohne Adminrechte). „Jetzt
aktualisieren“ fragt dann über Windows nach Administratorrechten und installiert die neue Version für alle Benutzer –
ohne Adminrechte bleibt es beim Hinweis. Bei zentraler Verteilung (z. B. Gruppenrichtlinie) dort ebenfalls die neue
Version hinterlegen, sonst versucht die Richtlinie beim Start erneut die alte zu installieren. Mit `UPDATECHECK=0` fragt sie
gar nicht bei GitHub nach (Registrierungswert `UpdateCheck` = 0 unter `HKLM` bzw. `HKCU\Software\LSM Display Resizer`);
die Einstellung ist dann in der App gesperrt. Benutzer ohne Administratorrechte bekommen bei einer Installation für alle
Benutzer keinen automatischen Update-Hinweis (sie könnten ihn nicht ausführen).

Bei Upgrades gilt:
- `UPDATECHECK` und `AUTOSTART` werden **nicht** von der vorherigen Installation übernommen. Bei jeder neuen Version dieselben
  Werte bzw. dieselbe Transformation (MST) angeben – sonst gelten wieder die Standardwerte (beide an).
- Die **älteren MSI-Dateien auf der Freigabe liegen lassen**, bis alle Rechner aktualisiert sind. Windows braucht die alte
  Datei, um die alte Version zu entfernen; fehlt sie, bricht das Update mit Fehler 1603/1714 ab. Seit 1.0.19 übernimmt ein
  Upgrade außerdem nicht mehr den Zustand einer nur angekündigten (advertised) alten Version.

### Portable EXE

1. Die EXE an einen festen Ort legen, z. B. `%LocalAppData%\Programs\LSM Display Resizer\`.
2. Starten – das Symbol erscheint im Infobereich (ggf. unter dem Pfeil „Ausgeblendete Symbole“).
3. Optional in den Einstellungen **„Mit Windows starten“** aktivieren.

Beim ersten Start einer heruntergeladenen Datei kann Windows SmartScreen warnen, weil sie nicht signiert ist
(„Weitere Informationen“ → „Trotzdem ausführen“).

### Einsatz im Benutzerkontext / in Domänennetzwerken

- Die App läuft als **normaler Benutzer** (`asInvoker`), braucht keine Administratorrechte.
- Einstellungen und Log liegen pro Benutzer in `%AppData%\LSM Display Resizer\` (wandert bei servergespeicherten Profilen mit).
- **Autostart** nutzt `…\CurrentVersion\Run` unter HKCU (pro Benutzer) bzw. beim MSI mit `ALLUSERS=1` unter HKLM
  (für alle Benutzer) – ohne Dienst oder geplante Aufgabe.
- **Signatur:** Zum Ausführen technisch nicht nötig. Ohne Signatur warnt aber SmartScreen bei heruntergeladenen Dateien.
  Wenn per Gruppenrichtlinie **AppLocker, WDAC oder Softwareeinschränkungen** aktiv sind, werden unsignierte Programme aus
  Benutzerordnern häufig blockiert. Am einfachsten: das MSI mit `ALLUSERS=1` nach `C:\Program Files` verteilen – die
  AppLocker-Standardregeln erlauben diesen Ordner. Sonst muss die IT eine Pfad- oder Hash-Regel freigeben oder die
  Dateien werden signiert.

## Bedienung

**Rechtsklick auf das Tray-Symbol:**

- **Aktiv / Pausiert** – automatische Anpassung ein- oder ausschalten (pausiert = graues Symbol mit rotem Punkt)
- **Einstellungen …** – auch per Doppelklick auf das Symbol oder durch erneutes Starten der EXE
- **Log anzeigen …** – letzte Aktionen, hilfreich bei der Fehlersuche
- **Nach Updates suchen …** – bzw. **Update auf Version … installieren …**, wenn eine neue Version gefunden wurde
- **Beenden**

**Einstellungen:**

Unten im Fenster: **OK** übernimmt und schließt, **Abbrechen** verwirft, **Übernehmen** übernimmt und lässt das Fenster
offen. Die App selbst läuft dabei immer im Infobereich weiter.

- *Allgemein*: Ein/Aus, Modus, Verhalten, Tastenkürzel, Monitortrennlinie, Autostart, ausführliches Log, **Sprache**
- *Feste Regeln*: Regeln hinzufügen, bearbeiten, löschen. Mit **„Aktuelles Fenster übernehmen“** bringt man ein Fenster
  in die gewünschte Größe auf dem Zielmonitor, wählt es aus der Liste – Programm, Monitor und Größe werden als Regel übernommen.
  Passen mehrere Regeln, gewinnt die genaueste (bestimmtes Programm vor `*`, bestimmter Monitor vor „Alle Monitore“).
- *Ausschlussliste*: Prozessnamen, deren Fenster nie angepasst werden.

**Tastenkürzel (optional):** Passt das aktive Fenster sofort an – mit passender fester Regel auf die Regelgröße,
sonst wird es nur vollständig in den Arbeitsbereich geholt. Standard: `Strg + Alt + R` (in den Einstellungen änderbar).

**Sprache:** Die Oberfläche gibt es auf Deutsch und Englisch – *Allgemein → System → Sprache*: „Automatisch“ folgt der
Windows-Anzeigesprache. Log-Einträge sind derzeit immer deutsch.

**Ablageposition beim Ziehen:** Standardmäßig bleibt beim Ziehen mit der Maus die linke obere Ecke dort, wo das Fenster
losgelassen wurde; nur die Größe ändert sich. Ohne diese Option wird – wie bei Win + Umschalt + Pfeil – auch die Position
relativ übertragen.

### Hintergrundbild über mehrere Monitore

Registerkarte **Hintergrundbild**: Ein großes Bild wird so auf alle Monitore verteilt, dass es nahtlos ineinander
übergeht, statt auf jedem Monitor doppelt zu erscheinen.

1. Bild auswählen. Es sollte mindestens so breit sein wie alle Monitore zusammen, die Vorschau warnt, wenn es zu klein ist.
2. Aufteilung wählen:
   - **Nach physischer Größe** (empfohlen): Die Größe der Bildflächen wird aus den Monitordaten (EDID) gelesen.
     So passen Übergänge auch bei unterschiedlich großen Monitoren oder unterschiedlicher Auflösung.
     *Rahmenkorrektur* (optional, Standard 0 mm = die Bilder stoßen direkt aneinander): Breite der Gehäuseränder
     zwischen den Bildflächen. Dann wird der Bildstreifen „hinter dem Rahmen“ ausgelassen, sodass schräge Linien über
     die Monitorgrenze in der Flucht weiterlaufen. Zwischen zwei Bildflächen **desselben** Monitors (Bild-neben-Bild,
     z. B. ein Ultrawide an zwei Eingängen) entfällt sie immer – erkannt an der gleichen Seriennummer in den Monitordaten.
     *Ausrichtung* und *Versatz* = wie die Monitore auf dem Tisch zueinander stehen. Alle Werte lassen sich anpassen.
     Gedacht für nebeneinander stehende Monitore.
   - **Nach Pixeln**: Aufteilung wie in den Windows-Anzeigeeinstellungen angeordnet, für jede Anordnung.
3. **Übernehmen und als Hintergrund setzen.** Die App erzeugt ein Gesamtbild und setzt es im Windows-Modus „Spannen“
   (nur für den angemeldeten Benutzer, ohne Adminrechte).

Optional wird das Bild **automatisch neu erstellt**, wenn sich die Monitoranordnung ändert (z. B. Laptop an der
Dockingstation). Beim ersten Setzen wird das bisherige Hintergrundbild gesichert und lässt sich mit
**„Vorherigen Hintergrund wiederherstellen“** zurückholen.

Grenzen: Gibt eine Gruppenrichtlinie das Hintergrundbild vor, überschreibt Windows es beim nächsten Anmelden (die App
weist darauf hin). Das Bild wird mittig zugeschnitten. Diashow und Windows-Blickpunkt werden durch das feste Bild ersetzt.

### Dateien

Alles liegt in `%AppData%\LSM Display Resizer\`:

| Datei | Inhalt |
|---|---|
| `settings.json` | Einstellungen (kann bei beendeter App auch von Hand bearbeitet werden) |
| `windows.json` | gemerkte Fenster je Programm: letzte normale Größe, Monitor, Form und Monitor je Konstellation (bei angedockten Fenstern samt Bereich). Übersteht Neustarts; Einträge, die 90 Tage nicht benutzt wurden, fallen heraus, höchstens 200 Programme. Gespeichert alle 5 Minuten und beim Beenden, vorherige Fassung als `.bak`. Zurücksetzen über das Menü (siehe oben) |
| `monitors.json` | zuletzt angeschlossene Monitore (höchstens 30) mit der Wahl „ein Bildschirm / zwei Bereiche“ und der Teilung (übernimmt beim ersten Start die frühere `splits.json`). Löschen = bei breiten Monitoren wird wieder gefragt |
| `log.txt` | Log, max. ca. 1 MB, danach wird nach `log.old.txt` rotiert; Einträge älter als 30 Tage werden täglich entfernt |
| `Hintergrund\` | erzeugtes Gesamtbild und Sicherung des vorherigen Hintergrundbilds |

Zusätzlich nur in `settings.json`: `debounceMilliseconds` (Standard 300) – Wartezeit nach einer Positionsänderung per
Tastatur/Programm, bevor geprüft wird.

## Bekannte Grenzen

- **Programme mit Administratorrechten:** Deren Fenster kann Windows-bedingt nur eine App anpassen, die selbst als
  Administrator läuft. Die App fordert diese Rechte bewusst nicht automatisch an. Bei Bedarf die EXE per Rechtsklick
  → „Als Administrator ausführen“ starten (der Autostart startet sie ohne Adminrechte). Im Log steht dann
  „Zugriff verweigert“.
- **Mindest-/Höchstgrößen:** Manche Programme erzwingen eigene Grenzen; dann wird die nächstmögliche Größe verwendet (siehe Log).
- **Neue Fenster:** In den ersten ca. 1,5 Sekunden nach dem Öffnen greift die App nicht ein, weil viele Programme ihre
  gespeicherte Position selbst wiederherstellen.
- **Anzeigeänderungen** (Laptop an-/abdocken, Monitor an-/abstecken, Standby): Windows räumt die Fenster zuerst selbst
  um, meldet aber nicht, wann es damit fertig ist. Die App erkennt das selbst: Jedes Fenster, das auf einem anderen
  Monitor gelandet ist und 1 Sekunde lang nicht mehr bewegt wird, passt sie ausgehend von seinem Zustand **vor** der
  Änderung an – Position und Größenverhältnis stimmen dann wieder, meist nach 2–3 Sekunden. Ruhen alle Fenster, prüft
  ein letzter Durchgang auch Fenster ohne eigene Bewegung (z. B. nur andere Auflösung). Spätestens nach der Höchstdauer
  (Standard 8 Sekunden, einstellbar) ist Schluss. Abschaltbar unter Allgemein → Verhalten. Die Ersatzanzeige
  (1024×768), die Windows beim Abstecken mit zugeklapptem Notebook kurz aktiviert, wird übersprungen: Angepasst wird
  erst auf dem nächsten echten Monitor, ausgehend vom Zustand davor.
- **Monitortrennlinie** (optional, standardmäßig aus): eine sehr dünne Linie an der Grenze zwischen zwei Monitoren,
  damit man sieht, wo ein Bildschirm endet – z. B. bei einem geteilten Ultrawide-Monitor. Farbe, Stärke (1–4 px, Standard
  1 px) und Deckkraft (Standard 60 %) sind einstellbar. Die Linie lässt Mausklicks durch, erscheint nicht in Taskleiste
  oder Alt+Tab und wird ausgeblendet, solange ein Vollbildprogramm aktiv ist.
- **Wieder geöffnete Fenster:** Schließt man ein Programmfenster und öffnet das Programm es später auf einem anderen
  Monitor mit seiner alten Größe (z. B. Outlook nach dem Abdocken), wird es angepasst, als wäre es dorthin verschoben
  worden. War es beim Schließen **angedockt** oder maximiert (auch beim Herunterfahren), kommt es wieder so an seinen
  Platz: in einer bekannten Konstellation wie zuletzt dort, sonst wie nach einem Monitorwechsel – ein Fenster, das einen
  Bereich des breiten Monitors ausfüllte, wird z. B. auf dem Laptop allein maximiert.
- **Anordnung pro Monitorkonstellation:** Die App merkt sich für jede Kombination angeschlossener Monitore (erkannt an
  der EDID-Seriennummer, weil Windows Geräte-IDs beim Andocken oft neu vergibt), auf welchem Monitor jedes Fenster lag. Wechselt man z. B. vom Laptop allein wieder auf Laptop + zwei
  Monitore, kommt jedes Fenster auf seinen Monitor zurück. Gemerkt wird nur der Monitor: Größe und Position normaler
  Fenster werden wie bei jedem Monitorwechsel vom letzten nicht-maximierten Zustand aus umgerechnet – eine Änderung auf dem
  anderen Monitor bleibt also erhalten. **Maximierte** Fenster bleiben maximiert und wechseln nur den Monitor,
  **angedockte** kommen in ihren Bereich zurück. In einer noch unbekannten Konstellation bleibt jedes freie Fenster auf
  dem Monitor, auf den Windows es gelegt hat, und wird dort umgerechnet; maximierte und angedockte kommen an den
  entsprechenden Platz (siehe *Breite Monitore*). Das Gedächtnis wird je Programm gespeichert und übersteht einen Neustart der App oder des Rechners
  (siehe [Dateien](#dateien)). Abschaltbar unter Allgemein → Verhalten.
  Hinweis: Windows 11 hat unter *System → Anzeige → Mehrere Bildschirme* eine ähnliche Option („Fensterpositionen
  basierend auf der Monitorverbindung speichern“); beide stören sich nicht – die App rechnet danach wie beschrieben vom letzten nicht-maximierten Zustand aus um.
- **Von Windows angedockte Fenster** ändert die App in ihrer Größe nicht; sie setzt sie nur nach einem Monitorwechsel in
  ihren Bereich zurück. Von der App gesetzte Bereiche (Maximieren auf einen Bereich, Bild-neben-Bild ausgeschaltet) kennt
  Windows nicht als angedockt – die Andock-Hilfe von Windows (Snap Assist) bietet sie deshalb nicht an.
- Im Modus *Prozentual* bewirkt das Tastenkürzel ohne passende feste Regel nur ein Einpassen in den Arbeitsbereich.
- Fenster ohne veränderbaren Rahmen (z. B. feste Dialoge) werden nicht angepasst. Warum ein Fenster ignoriert wurde,
  zeigt das Log mit der Option „Ausführliches Log“.

## Entwicklung

Voraussetzung: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build                     # Debug-Build
dotnet test                      # Unit-Tests (Größenberechnung, Regelauswahl)
dotnet run --project src/LSMDisplayResizer

# Release-Dateien lokal bauen
pwsh tools/Build-Release.ps1 -Version 1.2.3   # EXE + MSI nach artifacts/ (wie im Release)
```

Projektstruktur:

```
src/LSMDisplayResizer/
  Program.cs                  Einstieg, Einzelinstanz (Mutex), Fehlerbehandlung
  TrayApplicationContext.cs   Tray-Symbol und Menü
  Tracking/                   WinEvent-Hooks, Fensterfilter, Monitorwechsel-Erkennung
  Resizing/                   Größenberechnung, Regelauswahl, SetWindowPos
  Monitors/                   Monitorerkennung (EnumDisplayDevices, QueryDisplayConfig)
  Settings/                   Einstellungen (JSON), Autostart
  Overlay/                    Monitortrennlinie
  Wallpaper/                  Hintergrundbild über mehrere Monitore (EDID, Aufteilung, Setzen)
  UI/                         Einstellungen, Regel-Dialog, Fensterauswahl, Log-Fenster
  Interop/                    P/Invoke-Deklarationen
tests/LSMDisplayResizer.Tests/ xUnit-Tests
installer/                    MSI-Installer (WiX Toolset 5)
tools/                        Build-Release.ps1, Icons und Installer-Grafiken
```

### Release erstellen

Version taggen und pushen – der Workflow `.github/workflows/release.yml` baut MSI und EXE und legt das Release an:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

Die Version aus dem Tag erscheint in der App (Tray-Menü, Einstellungen, Log). Tags mit Bindestrich (z. B. `v1.1.0-beta1`)
werden als Vorabversion veröffentlicht.

## Fehler melden und mitmachen

Fehler und Wünsche bitte als [Issue](../../issues) melden – am besten mit Windows-Version, Monitoranordnung
(Auflösung, Skalierung) und dem Ausschnitt aus dem Log (`%AppData%\LSM Display Resizer\log.txt`, mit „Ausführliches Log“).
Pull Requests sind willkommen. Sicherheitslücken bitte nicht öffentlich melden, sondern wie in [SECURITY.md](SECURITY.md) beschrieben.

## Lizenz

LSM Display Resizer ist kostenlos und quelloffen unter der [MIT-Lizenz](LICENSE): Nutzung, Änderung und Weitergabe –
auch kommerziell – sind erlaubt, solange der Copyright- und Lizenzhinweis erhalten bleibt. Die Software wird ohne
Gewährleistung bereitgestellt.

Copyright © 2026 Sebastian Neumeyer
