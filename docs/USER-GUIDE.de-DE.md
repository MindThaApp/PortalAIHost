# Portal AI Host: Benutzerhandbuch

Portal AI Host betreibt ein KI-Modell auf deinem PC und teilt es mit deinen Portal-Apps. Deine Fragen und Dateien bleiben dabei auf deinen
eigenen Geräten. In diesem Handbuch erfährst du, was die einzelnen Teile der App machen, wofür die Einstellungen gut sind und was du tun kannst, wenn etwas nicht funktioniert.

Stellen, an denen ein Bild hingehört, sind mit `[screenshot: ...]` markiert.

## Was die Store-Version enthält

- Lade Chat- und Textmodelle auf deinem PC herunter und führe sie aus – mit Speicherbudget und Platzierung (Grafikkarte, Speicher oder Prozessor).
- Teile sie mit Portal-Apps auf diesem PC, mit einer Berechtigungsabfrage für jede App.
- Eine HomeLab-Registerkarte, die prüft, ob deine Heimserver und Geräte antworten, und eine Apps-Seite für die Portal-Begleit-Apps.
- Koppere andere Geräte in deinem Heimnetzwerk und nutze die Modelle dieses PCs von einem Laptop aus.
- Geräte-Seite: ein Gerät pausieren, Tageslimits, Ruhezeiten, welche Modelle jedes Gerät nutzen darf, Gaming-Modus.
- Zwei Modelle gleichzeitig für ein vertrauenswürdiges Gerät.
- Benachrichtigungen, Crash-Berichte (standardmäßig aktiviert, lassen sich aber ausschalten) und deine Daten bleiben auf deinen eigenen Geräten.

- Bild- und Videoerstellung, MP4-Ausgabe und Verbinden von Clips sowie Video-Hochskalierung auf Intel- und AMD-PCs (x64).
- Stimmen: Sprache-zu-Text, gesprochene Antworten und eine neue Stimme aus einer kurzen Aufnahme – nur, wenn die sprechende Person zugestimmt hat.
  Stimmen benötigen einen Intel- oder AMD-PC (x64).
- Der Relay-Zugriffsschlüssel (Abschnitt 13), jetzt, wo der Relay-Dienst aktualisiert ist.

**Noch nicht auf Arm-PCs:** Bild- und Videoerstellung, Videotools und Stimmen. Chat und das Teilen von Modellen funktionieren wie auf jedem anderen PC.
Ton in MP4-Videos verwendet den Audio-Encoder, der mit Windows geliefert wird; wenn dein PC ihn nicht hat, füge das Windows Media
Feature Pack unter Einstellungen > System > Optionale Funktionen hinzu.

**Nach Bedeutung in Fotobibliotheken suchen:** Apps, die den Host nutzen, können ihn bitten, Bilder und Wörter in einem gemeinsamen Raum zu beschreiben, sodass eine Fotobibliothek nach dem gesucht werden kann, was auf den Fotos zu sehen ist – in vielen Sprachen. Das passiert nur auf diesem PC und benötigt einen Intel- oder AMD-PC (x64).

## Inhalt

1. [Schnellstart](#1-schnellstart)
2. [Systemvoraussetzungen, Installation, Aktualisierung, Deinstallation](#2-systemvoraussetzungen-installation-aktualisierung-deinstallation)
3. [Sich zurechtfinden](#3-sich-zurechtfinden)
4. [Modelle](#4-modelle)
5. [Apps und Berechtigungen](#5-apps-und-berechtigungen)
6. [Ausprobieren](#6-ausprobieren)
7. [Leistungseinstellungen](#7-leistungseinstellungen)
8. [Benachrichtigungen](#8-benachrichtigungen)
9. [Andere Geräte die KI dieses PCs nutzen lassen](#9-andere-geräte-die-ki-dieses-pcs-nutzen-lassen)
10. [Geräte an diesem PC](#10-geräte-an-diesem-pc)
11. [Modellsteuerung und zwei Modelle gleichzeitig](#11-modellsteuerung-und-zwei-modelle-gleichzeitig)
12. [Deinen Heim-PC vom Laptop aus nutzen (Clientmodus)](#12-deinen-heim-pc-vom-laptop-aus-nutzen-clientmodus)
13. [Von unterwegs: das Relay und der Relay-Zugriffsschlüssel](#13-von-unterwegs-das-relay-und-der-relay-zugriffsschlüssel)
14. [Datenschutz und Absturzberichte](#14-datenschutz-und-absturzberichte)
15. [Wo deine Daten gespeichert sind, Sicherung und Entfernen](#15-wo-deine-daten-gespeichert-sind-sicherung-und-entfernen)
16. [Tastenkombinationen](#16-tastenkombinationen)
17. [Fehlerbehebung und FAQ](#17-fehlerbehebung-und-faq)
18. [Kommt später](#18-kommt-später)
19. [Support](#19-support)

---

## 1. Schnellstart

1. Installieren Sie Portal AI Host aus dem Microsoft Store und öffnen Sie es.
2. Das Willkommensfenster prüft Ihren PC (Speicher, Grafikkarte, freier Speicherplatz) und empfiehlt ein Modell. Wählen Sie
   **Mit empfohlenen Einstellungen starten** oder **Herunterladen**, um das Modell selbst auszuwählen. **Später wählen** überspringt diesen Schritt.
3. Suchen Sie das Symbol im Infobereich in der Nähe der Uhr. Portal AI Host wartet dort ganz still. Klicken Sie darauf, um kurz den Status zu sehen.
4. Öffnen Sie **Ausprobieren** und stellen Sie eine kurze Frage, um zu prüfen, ob das Modell funktioniert.
5. Wenn eine Portal-App zum ersten Mal KI nutzen möchte, fragt ein Hinweis, ob Sie das erlauben oder ablehnen möchten.

[screenshot: das Willkommensfenster mit dem empfohlenen Modell]

Wenn ein Laptop stattdessen die KI Ihres Heim-PCs nutzen soll, wählen Sie im Willkommensfenster **Meinen Heim-PC verwenden**. Siehe
[Abschnitt 12](#12-deinen-heim-pc-vom-laptop-aus-nutzen-clientmodus).

**Kostenlos oder kostenpflichtig:** Portal AI Host ist kostenlos. Für keine der Funktionen in diesem Handbuch brauchen Sie ein Konto, eine Anmeldung oder einen Kauf.

---

## 2. Systemvoraussetzungen, Installation, Aktualisierung, Deinstallation

### Voraussetzungen

| | Mindestanforderungen | Empfohlen |
|---|---|---|
| Windows | Windows 11 (21H2, Build 22000) oder neuer, x64 oder Arm64 | Dasselbe |
| Arbeitsspeicher | 8 GB | 16 GB oder mehr (32 GB oder mehr für die großen Modelle) |
| Grafik | Keines (das Modell läuft dann auf dem Prozessor, was langsamer ist) | Eine Vulkan-Grafikkarte mit 8 GB Videospeicher oder mehr (AMD, NVIDIA oder Intel) |
| Freier Speicherplatz | 5 GB | 25 GB |

Modelle sind jeweils 2 bis 20 GB groß. Arm64-PCs lassen das Modell auf dem Prozessor laufen. Eine Internetverbindung brauchst du nur, um
Modelle herunterzuladen und für den Relay; sobald ein Modell auf deinem PC liegt, funktioniert es offline.

### Installieren

Installiere die App über den Microsoft Store. Mehr brauchst du nicht: kein Python, keine Kommandozeile, keine andere Software. Die KI-Engine
ist Teil der App.

### Mit Windows starten

**Einstellungen > Allgemein > Mit Windows starten** (Standard: aus, abgesehen von „Mit den empfohlenen Einstellungen starten" im Begrüßungsfenster, das es einschaltet). Wenn es aktiviert ist, wartet Portal AI Host nach deiner Anmeldung im Tray, damit Apps es sofort nutzen können.
- Wenn der Schalter meldet, dass er nur in der installierten App verfügbar ist, nutzt du eine Entwicklungsversion.
- Wenn du ihn im Task-Manager (Autostart-Apps) ausgeschaltet hast, schalte ihn dort wieder ein.
- Wenn deine Organisation ihn vorgibt, ist der Schalter gesperrt.

### Aktualisieren

Der Store aktualisiert die App. Nach einem Aktualisieren öffnet einmal die Seite **Neuerungen**. Du kannst sie im App-Menü erneut öffnen.
Die Modelle bleiben bei Aktualisierungen unverändert an ihrem Platz.

### Deinstallieren

Entferne die App über **Windows-Einstellungen > Apps**. Modelle im Standardordner liegen in den eigenen Daten der App und werden
zusammen mit ihr entfernt. Einen Modellordner, den du selbst ausgewählt hast, lässt sie in Ruhe. Sieh dir
[Abschnitt 15](#15-wo-deine-daten-gespeichert-sind-sicherung-und-entfernen) an, bevor du deinstallierst, wenn du etwas behalten möchtest.

---

## 3. Sich zurechtfinden

Auf der linken Seite sind diese Seiten aufgeführt. Wenn das Fenster schmal ist, verschwindet die Liste hinter der Menüschaltfläche.

| Seite | Wofür sie gut ist | Tastenkürzel |
|---|---|---|
| Start | Status, das aktive Modell, Speichernutzung, die App, die gerade KI verwendet | Ctrl+1 |
| Modelle | Modelle herunterladen, verwenden und entfernen. Zwei Registerkarten: **Modelle** und **Downloads** | Ctrl+2 |
| Geräte und Apps | Portal-Apps zulassen oder entfernen, pausieren, Priorität festlegen | Ctrl+3 |
| Geräte dieses PCs | Die Laptops und Smartphones, die mit diesem PC gekoppelt sind (siehe [Abschnitt 10](#10-geräte-an-diesem-pc)) | Ctrl+4 |
| Ausprobieren | Eine kurze Frage an das Modell stellen | Ctrl+5 |
| HomeLab | Läuft meine Heimserver? (siehe [HomeLab](#homelab-laufen-meine-heimdienste)) | |
| Apps | Die Portal-Begleit-Apps finden und öffnen, die mit dem Host zusammenarbeiten | |
| Einstellungen | Alles, was du einstellen kannst | Ctrl+, |
| Info | Version, Lizenzen und Feedback | F1 |

Im App-Menü gibt es Einstellungen, Tastenkombinationen, Neuerungen und Info.

**Registerkarte Downloads.** Modelle, die gerade heruntergeladen werden, sowie abgeschlossene oder fehlgeschlagene Downloads
findest du auf der Registerkarte **Downloads** der Seite Modelle, damit die Seite Start sich ganz dem konzentriert, was
gerade läuft. Ein kleines Badge auf der Registerkarte zeigt an, wenn etwas in Arbeit ist.

**Seite Apps.** Sie listet die Portal-Begleit-Apps auf, die auf diesem PC installiert sind, mit einer Schaltfläche, um
jede einzelne davon zu öffnen, und schlägt dir die Apps vor, die du noch nicht hast. **Aktualisieren** prüft noch einmal,
und **Ausgeblendete Vorschläge wiederherstellen** holt die Vorschläge zurück, die du geschlossen hast.

**Einstellungen** öffnet sich auf einer Startseite mit Live-Statuskarten und einem Suchfeld, darunter eine kurze Liste
mit Themen: KI auf diesem PC, Tempo und Speicher, Modelle und Speicherplatz, Andere Geräte, Aussehen und Bedienung,
Datenschutz, Funktioniert mit und Tool-Zugriff. Seltener genutzte Optionen stecken unter **Feinabstimmung**, und jedes
Thema hat eine Schaltfläche **Standardwerte wiederherstellen**. Ältere Bezeichnungen, die in diesem Leitfaden verwendet
werden, heißen in diesen Themen jetzt anders: Leistung gibt es unter Tempo und Speicher, Darstellung unter Aussehen und
Bedienung, und Allgemein, Benachrichtigungen und Systemeinstellungen findest du über das Suchfeld.

**Update-Leiste.** In der Store-Version zeigt eine Leiste oben im Fenster an, wenn der Microsoft Store eine neuere
Version hat, together with einer Schaltfläche, die die Store-Seite öffnet. Schließe sie, um sie auszublenden. Die App
selbst lädt nichts herunter und installiert nichts.

**Home** zeigt an, ob die KI Bereit, Antwortet gerade oder Modell wird vorbereitet ist, ob sie im Ruhezustand ist (das Modell wacht auf, sobald eine App es
braucht) – oder ob noch kein Modell geladen ist. **JETZT** zeigt, welche App gerade eine Antwort bekommt und wie viele Wörter pro Sekunde. Außerdem
siehst du, wie viel Arbeitsspeicher und Videospeicher das Modell verbraucht, dazu eine Schaltfläche **Jetzt laden** / **Jetzt entladen**. **HEUTE** zählt
die Anfragen jeder App. Eine Statuskarte meldet „Alles in Ordnung" oder listet auf, worauf du achten solltest – jeweils mit einem Klick zu beheben, etwa
Modell laden, Engine neu starten, Dateien prüfen oder Leistungseinstellungen öffnen.

[screenshot: Startseite, während eine App das Modell nutzt]

Das Tray-Symbol öffnet ein kleines Pop-up: Modell, Speicher, letzte Anfrage und Warteschlange, dazu **App öffnen** und **Modell entladen**.

[screenshot: das Tray-Pop-up]

Wenn das Hostprogramm nicht läuft, bietet Start **Portal AI Host starten**. Hat es sich unerwartet mehrmals geschlossen, weist eine Meldung im
**Abgesicherten Modus** darauf hin, dass mit vorsichtigen Einstellungen gestartet wurde. Deine Apps funktionieren weiterhin; starte den PC neu, wenn es
immer wieder passiert.

---

## 4. Modelle

Ein Modell ist die KI, die die Arbeit erledigt. **Modelle** (Ctrl+2) zeigt dir, was du hast und was du hinzufügen kannst.

### Empfohlenes Modell

Beim ersten Start und auf der Startseite wird „das beste Modell für diesen PC“ empfohlen – mit einer kurzen Begründung, die auf deinem Arbeitsspeicher, dem Grafikspeicher und dem freien Festplattenspeicher beruht. Wenn ein besseres Modell verfügbar wird, zeigt ein Balken **Ein besseres Modell ist verfügbar**. Dein aktuelles Modell bleibt, bis das neue bereit ist, und du entscheidest, wann du das alte entfernst.

### Ein Modell herunterladen

1. Öffne **Modelle**. Wähle ein Modell unter **Modelle zum Hinzufügen**.
2. Drücke **Herunterladen**. Ein Balken zeigt den Fortschritt und die restliche Zeit an.
3. Du kannst jederzeit **Anhalten** und **Fortsetzen**. **Beenden** verwirft den bereits heruntergeladenen Teil (nach einer Bestätigung).
4. Der Host prüft die heruntergeladenen Dateien, bevor er sie verwendet.
5. Wenn er fertig ist, drücke **Modell verwenden**.

Der Fortschritt jedes Downloads wird auf der Registerkarte **Downloads** auf der Modelle-Seite angezeigt. Downloads können nach einem Neustart fortgesetzt und werden Datei für Datei geprüft. Für einen Download muss genug freier Festplattenspeicher vorhanden sein; falls nicht, zeigt die Seite an, wie viel fehlt, und bietet **Ordner in den Einstellungen ändern** an. Der PC bleibt aktiv, solange ein Download läuft (Einstellungen > Leistung, standardmäßig aktiviert).

[screenshot: Modelle-Seite mit einem laufenden Download]

Ein Modell mit dem Hinweis „Dieses Modell ist für diesen PC möglicherweise zu groß“ kannst du trotzdem herunterladen, aber es läuft dann vielleicht langsam oder passt nicht ganz.

### Details, Dateien prüfen, erneut herunterladen, entfernen

- **Details** zeigt, wofür das Modell gut ist, was du beachten solltest, welchen Speicher es braucht, welche Lizenz es hat, wann es zuletzt verwendet wurde und wie viel Platz es belegt.
- **Dateien prüfen** prüft ein Modell auf dem Datenträger noch einmal. Dabei wird nie etwas gelöscht. Ein beschädigtes Modell ist als **Beschädigt** markiert.
- **Erneut herunterladen** (bei einem beschädigten Modell) entfernt die beschädigte Kopie und lädt sie neu herunter. Nichts anderes wird gelöscht.
- **Entfernen** nimmt ein Modell von diesem PC herunter, nachdem eine Bestätigung zeigt, wie viel Platz das freigibt. Wenn das Modell gerade verwendet wird, entlädt der Host es zuerst und fragt dich, was stattdessen genutzt werden soll. Es werden nur Dateien gelöscht, die der Host selbst heruntergeladen hat.

### Dein eigenes Modell hinzufügen

Mit **Modell hinzufügen** kannst du eine `.gguf`-Datei auswählen. Der Host legt dafür seine eigene Kopie im Modellordner an. Dein Original wird niemals geändert oder verschoben. Die Zeile ist als **Von Ihnen hinzugefügt** markiert, und der Host kann nicht abschätzen, wie viel Speicher das Modell braucht – probiere es einfach aus. **Entfernen** löscht bei einem solchen Modell nur die Kopie des Hosts.

### Vorhandene Modelle auf diesem PC nutzen (direkt, schreibgeschützt)

Portal AI Host kann auch `.gguf`-Modelle in anderen Apps erkennen, die du schon hast, ohne sie zu kopieren:

- **Automatische Prüfung beim Start:** Ein kurzer Hintergrundcheck (max. 3 Sekunden) sucht an bekannten
  Speicherorten nach Ollama, LM Studio, Hugging Face Cache, Jan, GPT4All, ComfyUI und allen Ordnern, die du
  hinzugefügt hast. Gefundene Modelle zeigen ein Badge mit der Quelle (zum Beispiel **Aus Ollama** oder
  **Aus LM Studio**).
- **Nach Modellen suchen:** Auf der Seite **Modelle** werden deine Laufwerke nach `.gguf`- und `.safetensors`-Dateien
  mit mindestens 100 MB durchsucht (bis zu 60 Sekunden, mit Fortschrittsbalken und **Abbrechen**-Schaltfläche).
  Windows, Program Files, `$Recycle.Bin`, Systemordner und OneDrive-Cloud-Platzhalter werden übersprungen.
- **Ordner wählen** und **Einstellungen > Modelle > Weitere Modellordner:** Wähle einen Ordner aus, der nach Modellen
  überwacht werden soll, oder sieh dir die überwachten Ordner in den Einstellungen an und entferne sie.
- **Schreibgeschützt und am Originalort:** Gefundene Dateien werden niemals kopiert, verschoben, umbenannt, verändert
  oder gelöscht. Nicht unterstützte Formate (zum Beispiel `.safetensors` oder `.gguf`-Dateien nur für Diffusion) werden
  ausgegraut angezeigt, mit dem Grund als Tooltip. Wenn eine Datei auf dem Datenträger verschwindet, wird sie als
  **Fehlt** markiert; **Aus Liste entfernen** verwirft nur den Pfad.
### LoRAs und Schnell (Lightning)-Presets

- **LoRA-Filter:** Wähle auf **Modelle** den Filter-Chip **LoRAs**, um LoRA-Adapter anzuzeigen. Lokale LoRA-Dateien
  (`.safetensors`, `.ckpt`, `.pt`), die in deinen `loras`-Ordnern liegen (Host `<models>\loras` und ComfyUI
  `models\loras`), werden schreibgeschützt am Originalort angezeigt, ohne die Originaldateien zu kopieren, zu verschieben
  oder zu verändern.
- **Abgleich der Basismodelle:** Jedes LoRA vermerkt, für welche Basismodell-Familie es gedacht ist (zum Beispiel `SDXL`,
  `Wan 2.1`, `Wan 2.2` oder `Qwen-Image`). Bild- und Videogenerierungen unterstützen bis zu 8 LoRAs mit Stärke
  `0.0`–`2.0` und blockieren nicht passende Basismodell-Paare mit einem Fehler, bevor sie starten.
- **Schnell (Lightning)-Preset:** Unterstützte Bild- und Videomodelle zeigen auf **Modelle** einen Schalter
  **Schnell (Lightning)**, und Bild-/Videojobs akzeptieren `speed_preset: "fast_lightning"`. Mit
  `speed_preset: "fast_lightning"` werden Schritte und CFG auf die dokumentierten Werte des LoRAs gesetzt (4 Schritte,
  CFG 1.0, `euler`-Sampler für SDXL, Wan 2.1 und Wan 2.2; plus Qwen-Image in Personal-Builds), und das passende
  Lightning-LoRA wird angehängt, wenn es in deinen `loras`-Ordnern gefunden wird.
- **Store- vs. Personal-Lizenzen:** Katalogeinträge und Presets ohne kommerzielle Lizenz oder mit unklarer Lizenz
  (zum Beispiel Qwen-Image Lightning unter der Qwen Research License) sind nur in Personal-Builds verfügbar und im
  Store-Build-Katalog sowie bei den Lightning-Presets ausgeschlossen; lokal gefundene LoRA-Dateien bleiben
  schreibgeschützt sichtbar.

### Speicherplatz freigeben

**Speicherplatz freigeben** listet Rückstände auf, die die App selbst erzeugt hat: unvollständige Downloads, die nicht
fortgesetzt werden, alte Kopien, die nach dem Verschieben deiner Modelle übrig bleiben, und Modelle, die eine Prüfung als
beschädigt erkannt hat. Du bestätigst, bevor etwas entfernt wird. Modelle, die du verwendest, und Dateien, die selbst
hinzugefügt hast, werden nie gelistet. Unvollständige Downloads, die du noch fortsetzen kannst, bleiben eine Woche erhalten.

### Modellordner und Verschieben deiner Modelle

**Einstellungen > Modellordner** legt fest, wohin neue Downloads gehen. Lass das Feld leer, um den Standardordner zu
verwenden; gib einen vollständigen Pfad wie `D:\Models` ein und drücke Enter. Bereits heruntergeladene Modelle werden
nicht verschoben oder gelöscht. Sie bleiben, wo sie sind, und bleiben gelistet. Um sie zu verschieben, bestätige
**Meine Modelle dorthin verschieben**. Sie werden kopiert, geprüft, und erst danach werden die alten Kopien entfernt. Das
gerade verwendete Modell wird entladen, solange das läuft, und **Verschieben abbrechen** lässt alles dort, wo es war.

### Speicherbudget und Balken

Die **Speicherbudget**-Balken auf der Seite „Modelle" zeigen Arbeitsspeicher und Grafikspeicher: wie viel die geladenen
Modelle belegen, wie viel während des Ladens reserviert wird und wie viel frei ist, gemessen an deinen Grenzwerten (see
[Abschnitt 7](#7-leistungseinstellungen)). Eine Last, die über dein Speicherlimit gehen würde, wird mit einer klaren
Begründung abgelehnt, bevor überhaupt etwas gestoppt wird.

[screenshot: die Speicherbudget-Balken mit zwei geladenen Modellen]

### Ausführungsort: Grafikkarte, Arbeitsspeicher oder nur Prozessor

Wo ein Modell läuft, legst du unter **Einstellungen > Leistung > Ausführen auf** fest (Automatisch, Grafikkarte,
Prozessor). Ein Modell, das nicht auf die Grafikkarte passt, läuft teilweise auf dem Prozessor (langsamer). Siehe auch
die Platzierung pro Modell in [Abschnitt 11](#11-modellsteuerung-und-zwei-modelle-gleichzeitig), die **Nur Prozessor** enthält.

### Grenzwerte und kostenlos versus kostenpflichtig

- Alle Modelle in der Liste sind kostenlos für die kommerzielle Nutzung (Apache 2.0- oder MIT-Lizenzen); jedes Modell
  zeigt seine eigene Lizenz.
- Modelle werden von den Seiten ihrer Herausgeber auf Hugging Face heruntergeladen. Der Host akzeptiert nur eine
  vertrauenswürdige, signierte Modellliste. Wenn er diese Liste nicht laden kann, zeigt ein Hinweis **Modellliste nicht
  verfügbar**; Modelle, die bereits auf diesem PC sind, funktionieren weiterhin.

### Fehlerbehebung

- *Keine Modelle zum Herunterladen in der Liste:* Prüfe deine Internetverbindung und drücke **Erneut versuchen** auf Start.
- *Download stoppt:* drücke **Fortsetzen**; wenn zu wenig freier Speicher vorhanden ist, gib Speicherplatz frei oder ändere den Ordner.
- *Modell „ist möglicherweise zu groß":* Wähle ein kleineres Modell oder reduziere die Last unter Einstellungen > Leistung.

---

## 5. Apps und Berechtigungen

Öffnen Sie **Geräte und Apps** (Ctrl+3).

- **Warten auf Ihre Antwort:** Hier erscheint eine App, die die Nutzung der KI angefragt hat, zusammen mit einer Abfrage („Voice Portal darf KI auf diesem
  PC verwenden?“). Wählen Sie **Zulassen**, **Nicht zulassen** oder **Später entscheiden**. Die Abfrage zeigt, ob es sich um eine verifizierte Portal-App
  handelt, um eine installierte App, die keine Portal-App ist, oder um eine nicht verifizierte App (dann wird der Ordner genannt, aus dem sie gestartet
  wird; lassen Sie sie nur zu, wenn Sie sie selbst gestartet haben).
- **Apps, die Ihren KI-Host verwenden dürfen:** Jede zulässige App zeigt die Anfragen von heute und den Zeitpunkt der letzten Verwendung.
  - **Anhalten** lehnt neue Anfragen ab, bis Sie die App wieder fortsetzen; die App behält ihren Zugriff.
  - **Priorität** (Hoch, Normal, Niedrig) legt fest, wer zuerst kommt, wenn mehrere Apps gleichzeitig anfragen. Interaktive Anfragen haben Vorrang vor
    Stapelverarbeitung, und eine lange wartende Anfrage rückt auf, damit eine App mit niedriger Priorität nicht dauerhaft übergangen wird.
  - **Zugriff entfernen** stoppt die App, bis Sie sie wieder zulassen. **Rückgängig** wird nur kurz angezeigt.

Apps müssen fragen, bevor sie den Host verwenden dürfen. Der Host lauscht nur auf diesem PC, solange Sie die Freigabe für andere Geräte nicht aktivieren
(Abschnitt 9).

[screenshot: Seite „Geräte und Apps“ mit einer wartenden und einer zulässigen App]

Entwickler: Der Host bietet eine OpenAI-kompatible lokale API unter `http://127.0.0.1:41870` (Chat-Completions mit Streaming,
Embeddings, Modellliste). Siehe `api-v1.md`.

**Wo es gespeichert wird:** zulässige Apps und ihre Token werden im Datenordner des Hosts gespeichert und sind für Ihren Windows-Benutzer geschützt.
Wenn Sie einer App den Zugriff entfernen, wird auch ihr Token entfernt.

### Tool-Zugriff

Über den Tool-Zugriff können ein Skript, ein Editor oder ein Kommandozeilenprogramm auf diesem PC die KI hier nutzen, ohne über eine App zu laufen.
Standardmäßig ist er deaktiviert. Öffnen Sie **Einstellungen > Tool-Zugriff**, aktivieren Sie ihn und wählen Sie **Token erstellen**. Überprüfen Sie
Name und Grenzen (was das Token tun darf und, wenn Sie möchten, wann es außer Kraft tritt) und erstellen Sie es dann. Das Token wird nur einmal
angezeigt, kopieren Sie es also in das Tool. Token funktionieren nur auf diesem PC, niemals von anderen Geräten aus. **Widerrufen** stoppt das Tool
sofort; das Token bleibt in der Liste stehen, ausgegraut.

### Funktioniert mit

„Funktioniert mit" ermöglicht es dieser App, die Modelle anderer Apps zu nutzen, die bereits auf diesem PC laufen, etwa Ollama, LM Studio oder Jan. Standardmäßig ist sie deaktiviert. Öffnen Sie **Einstellungen > Funktioniert mit**, aktivieren Sie **Vorhandene Apps nutzen** und wählen Sie **Erneut suchen**, um zu sehen, welche dieser Apps laufen. Wählen Sie bei den gewünschten Apps **Hinzufügen** oder **Manuell hinzufügen**, um eine Adresse wie 127.0.0.1:8080 einzugeben. Diese Apps funktionieren über die Adresse, die sie auf diesem PC veröffentlichen, und akzeptiert werden nur Adressen auf diesem PC. Wenn eine App nach einem API-Key fragt, fügen Sie ihn einmal ein: Er bleibt auf diesem PC, ist für Ihr Windows-Konto geschützt und wird nie wieder angezeigt. Jede App zeigt, ob sie läuft und wie viele Modelle sie hat, und was jedes Modell kann, wird in Textform angezeigt. Wenn eine App dazu nichts angibt, steht dort „Von dieser App nicht gemeldet", und Sie können die Fähigkeit selbst ankreuzen, wenn Sie wissen, dass das Modell sie hat. Öffnen Sie dann **Geräte und Apps** und schalten Sie **Modelle von Apps nutzen, die Sie ausführen, etwa Ollama** für jede App ein, die Sie zulassen möchten; standardmäßig ist sie deaktiviert. **Entfernen** hebt nur die Verbindung auf, und aus der anderen App wird nichts gelöscht. Diese App ist nicht mit diesen Apps verbunden; ihre Namen dienen nur dazu, anzugeben, welche Apps sie nutzen kann.

### Editoren und Chat-Apps (MCP), nur im persönlichen Build

Der persönliche Build enthält ein kleines Programm, `portal-ai-host-mcp.exe`, mit dem Editoren und Chat-Apps, die MCP unterstützen, die Modelle auf diesem PC nutzen können. Öffnen Sie **Einstellungen > Tool-Zugriff**. Wählen Sie in der Karte **Editoren und Chat-Apps (MCP)** **Token für MCP erstellen** (Chat und Embeddings sind bereits angekreuzt, und Sie prüfen das, bevor der Token erstellt wird), dann **Konfiguration kopieren** und fügen Sie den Text in die MCP-Einstellungen der App ein. Setzen Sie Ihren Token an die Stelle, an der im Text „Hier Ihren Tool-Token einfügen" steht: Der kopierte Text enthält niemals einen Token. Die Karte zeigt, wo das Programm liegt; wenn es nicht neben der App liegt, ist es im persönlichen Build enthalten. Das Programm greift nur auf diesen PC zu, und **Widerrufen** unter Tool-Zugriff stoppt es sofort.

---

## 6. Ausprobieren

**Ausprobieren** (Ctrl+4) prüft, ob das Modell funktioniert. Gib eine kurze Frage ein und drücke **Fragen** (oder Ctrl+Enter). **Beenden** stoppt die Antwort, **Leeren** löscht die Seite. Dir werden Vorschlagsfragen angeboten. Angezeigt wird, wie lange die ersten Wörter gebraucht haben und wie hoch die Geschwindigkeit in Token pro Sekunde ist. Nichts, was du hier eingibst, wird gespeichert.

[screenshot: Ausprobieren mit einer Antwort und der Zeile mit den Zeiten]

---

## 7. Leistungseinstellungen

**Einstellungen > Leistung** sorgt dafür, dass die KI deinen PC nicht ausbremst. Änderungen gelten sofort; ein Modell, das nicht mehr
passt, wird mit den neuen Grenzen neu geladen oder entladen (es bleibt auf dem Datenträger). **Auf Standard zurücksetzen** stellt den
Abschnitt wieder her.

| Einstellung | Was sie bewirkt | Standard |
|---|---|---|
| Leistung | Eine Voreinstellung: **Leise** (etwa halb so schnell, der PC bleibt reaktionsfreudig), **Ausgewogen** (gutes Tempo, deine Programme haben Vorrang), **Schnell** (schnellste Antworten, andere Programme können langsamer werden), **Benutzerdefiniert** | Ausgewogen |
| Maximaler Arbeitsspeicher für KI | Die KI nutzt nie mehr Arbeitsspeicher, als hier festgelegt ist | 80 % des Arbeitsspeichers des PCs |
| Immer frei lassen | Arbeitsspeicher, der für deine anderen Programme frei bleibt | Wird von der Voreinstellung festgelegt |
| Ausführen auf | **Automatisch** (Grafikkarte, wenn das hilft), **Grafikkarte** (am schnellsten, wenn das Modell passt), **Prozessor** (langsamer, lässt die Grafikkarte für Spiele frei) | Automatisch |
| Grafikspeicher für KI | Eine Obergrenze für den Grafikspeicher, den die KI nutzen darf | Wird von der Voreinstellung festgelegt |
| Prozessorkerne | Weniger Kerne halten deinen PC reaktionsfreudig | Wird von der Voreinstellung festgelegt |
| Priorität | **Niedrig** (deine eigene Arbeit zuerst) oder **Normal** | Niedrig |
| Maximale Prozessorauslastung | Eine Obergrenze für die Prozessorauslastung | Keine Begrenzung (100 %) |
| Zurückfahren, wenn | Die KI läuft mit der niedrigsten Priorität und nutzt höchstens die Hälfte deines Prozessors; danach kehrt sie zum Normalzustand zurück. Wähle einen dieser Punkte: Ein Spiel oder Vollbildprogramm läuft, der PC läuft im Akkubetrieb, eine Portal-App ist mit einer Live-Aufgabe wie dem Diktat beschäftigt | Vollbildprogramm, Akkubetrieb und beschäftigte App sind aktiviert |

**Hintergrund-Stapelplanung** (im Thema Tempo und Speicher) steuert die Hintergrundarbeiten in der Warteschlange: Pausiere sie,
während der PC im Akkubetrieb läuft, pausiere sie, während ein Spiel oder eine anspruchsvolle Grafikaufgabe läuft, und lasse sie
optional nur nachts zwischen den Zeiten laufen, die du wählst. Interaktiver Chat, Diktat und die Apps, die du gerade nutzt, warten
nie darauf. Bild- und Videoaufträge, die liefen, als der Host neu gestartet wurde, werden danach fortgesetzt.

Unter **Arbeitsspeicher im Leerlauf freigeben** in **Einstellungen > Allgemein** wählst du **Modell geladen lassen**, **Nach 5 Minuten**
oder **Nach 10 Minuten** (Standard: 10 Minuten, im Akkubetrieb 5 Minuten). Das Modell wird geladen, sobald eine App es das nächste Mal
anfordert. Geladen zu lassen beschleunigt die Antworten, verbraucht aber dauerhaft Arbeitsspeicher.

Die Hinweise am Regler sagen, ob der gewählte Arbeitsspeicher ein Modell vollständig auf der Grafikkarte, teilweise auf dem Prozessor
oder nur auf dem Prozessor abildet, und schlagen ein kleineres Modell vor, wenn das aktuelle nicht mehr passt.

[screenshot: Einstellungen > Leistung]

**Fehlerbehebung:** Langsame Antworten auf einem PC mit Grafikkarte bedeuten in der Regel, dass das Modell nur teilweise in die Grafikkarte passt. Wähle ein kleineres Modell oder erhöhe den Grafikspeicher für KI. Wenn dein PC bei der Nutzung ruckelt, wähle Leise oder reduziere die Maximale Prozessorauslastung.

---

## 8. Benachrichtigungen

**Einstellungen > Benachrichtigungen** steuert die kurzen Windows-Meldungen, die angezeigt werden, wenn du gebraucht wirst und das Fenster geschlossen ist. Sie bleiben still, solange ein Vollbildprogramm im Vordergrund ist, und wiederholen sich nie öfter als alle paar Minuten.

| Schalter | Bedeutung |
|---|---|
| Ein Modelldownload wird abgeschlossen oder schlägt fehl | Standardmäßig aktiviert |
| Eine App bittet um Genehmigung | Standardmäßig aktiviert |
| Die KI-Engine wird beendet oder eine Prüfung schlägt fehl | Standardmäßig aktiviert |
| Ein Gerät koppelt sich oder verbindet sich von unterwegs | Standardmäßig aktiviert (die Benachrichtigungen aus [Abschnitt 10](#10-geräte-an-diesem-pc)) |

Jede einzelne Option kannst du separat ausschalten. **Auf Standard zurücksetzen** auf derselben Seite stellt sie wieder her.

---

## 9. Andere Geräte die KI dieses PCs nutzen lassen

**Einstellungen > Andere Geräte.** Standardmäßig aus. Wenn sie aktiviert ist, kann dein eigener Laptop oder ein anderer
PC in deinem Heimnetz danach fragen, die KI dieses PCs zu nutzen. Ein Gerät muss zuerst mit einem Code gekoppelt werden,
und jede App darauf braucht weiterhin deine Freigabe.

### Gerät koppeln

1. Aktiviere **Anderen Geräten die Nutzung der KI dieses PCs erlauben**. Windows fragt möglicherweise, ob eine
   Netzwerkregel erlaubt werden soll.
2. Drücke **Gerät koppeln**. Es erscheinen ein Code und ein QR-Code, und **Link kopieren** kopiert einen Koppellink.
3. Öffne auf dem anderen Gerät die Portal-App (oder Portal AI Host im Client-Modus, [Abschnitt 12](#12-deinen-heim-pc-vom-laptop-aus-nutzen-clientmodus)),
   wähle die Verbindung mit einem PC aus und scanne dann den Code, gib ihn ein oder füge den Link ein.
4. Bevor etwas gesendet wird, prüft das Gerät, dass es wirklich mit diesem PC spricht, und zeigt dann den Namen des PCs
   und einen Fingerprint zur Bestätigung an.

Der Code gilt einmal, 5 Minuten lang, für ein Gerät. Falsche Versuche verbrauchen ihn; erstelle einen neuen mit
**Gerät koppeln**. **Koppeln abbrechen** beendet ihn.

[screenshot: der Koppelcode und der QR-Code]

### Gekoppelte Geräte

Jedes gekoppelte Gerät wird mit dem Zeitpunkt der letzten Nutzung und einer Schaltfläche **Entfernen** aufgelistet.
Wenn du ein Gerät entfernst, wird der Zugriff sofort gestoppt und laufende Anfragen werden beendet. Das Gerät muss sich
erneut koppeln, um wieder zuzugreifen. Höchstens **16** Geräte können gekoppelt werden.

### Weitere Einstellungen in dieser Karte

- **Diesen PC auch von unterwegs erreichen** (das Relay), siehe [Abschnitt 13](#13-von-unterwegs-das-relay-und-der-relay-zugriffsschlüssel).
  Standard: aktiv, sobald Andere Geräte aktiviert sind.
- **Relay-Zugriffsschlüssel**, siehe Abschnitt 13. Standard: Aus.
- **Geräte dürfen Modelle ersetzen**, siehe [Abschnitt 11](#11-modellsteuerung-und-zwei-modelle-gleichzeitig). Standard: Aus.

**Was über das Netzwerk geht:** Anfragen und Antworten werden verschlüsselt zwischen deinen eigenen Geräten übertragen.
Die Verbindung im Heimnetz verwendet ein Zertifikat, das das Gerät beim Koppeln gespeichert hat. Nichts geht an einen
Server von uns – außer, wenn du es willst, an das blinde Relay (Abschnitt 13).

**Fehlerbehebung:** *Ein Gerät findet diesen PC nicht:* Prüfe, ob beide im selben Netzwerk sind, ob dieser PC wach ist
und ob der Host läuft. *Der Code ist „nicht richtig" oder „abgelaufen":* Erstelle einen neuen. *„Nicht im Heimnetz":*
Koppel dich zuerst einmal zu Hause.

---

## 10. Geräte an diesem PC

Die Seite **Geräte dieses PCs** zeigt eine Karte pro gekoppeltem Laptop. Hier siehst du, was jeder Laptop gerade tut, und kannst ihn begrenzen.

[screenshot: Geräte an diesem PC mit zwei Gerätekarten]

### Was eine Karte anzeigt

- Status (Online, Inaktiv, Offline), Route (Heimnetzwerk oder Relay (unterwegs)) und wann er zuletzt gesehen wurde.
- Was er gerade ausführt und was gerade wartet.
- Die Anfragen und Token von heute, mit einem 7-Tage-Balken, aufgeteilt nach App.
- Das verwendete Modell, wer es geladen hat, dazu die Geschwindigkeit in Token pro Sekunde und die Zeit bis zum ersten Byte.

### Steuerelemente

| Steuerelement | Was es tut |
|---|---|
| Anhalten / Fortsetzen | Hält das gesamte Gerät an oder nur eine seiner Apps. Der Laptop bekommt eine deutliche "angehalten"-Antwort und nutzt seine eigene Fallback-Option, falls du eine eingerichtet hast. |
| Umbenennen | Ändert den Namen, der für das Gerät angezeigt wird |
| Grenzwerte | Priorität, tägliche Grenzwerte, Ruhezeiten und erlaubte Modelle (siehe unten) |
| Modellsteuerung (Schalter) | Ermöglicht diesem Gerät, Modelle zu laden und zu entladen. Siehe [Abschnitt 11](#11-modellsteuerung-und-zwei-modelle-gleichzeitig) |
| Zurücknehmen | Entlädt das Modell, das dieses Gerät geladen hat. Die eigene Auswahl dieses PCs gilt wieder. Es wird keine Modelldatei angefasst. |
| Entfernen | Entfernt das Gerät. Der Zugriff endet sofort und der Nutzungsverlauf wird gelöscht. Modelle werden nicht angefasst. |

**Grenzwerte** (unter der Schaltfläche **Grenzwerte** der Karte, dann **Speichern**):

- **Gleiche Priorität wie die Apps dieses PCs.** Aus (Standard): Die Apps dieses PCs gehen zuerst. Ein: Das Gerät wartet in derselben Schlange.
- **Anfragen pro Tag** und **Token pro Tag.** Standard: kein Grenzwert. Ist er aufgebraucht, wird dem Gerät mitgeteilt, dass es auf diesem PC nach Mitternacht wiederkommen soll.
- **Ruhezeiten**, mit **Von** und **Bis** (Zeit dieses PCs). In diesen Zeiten bekommt das Gerät keine Antworten. Standard: Aus.
- **Modelle, die dieses Gerät verwenden darf.** Standard: alle Modelle.

### Spielmodus

Oben auf der Seite. **Standard: Aus.** Wenn er aktiviert ist, wird Anfragen von anderen Geräten mitgeteilt, dass dieser PC beschäftigt ist, solange du spielst, damit die Spiele die Grafikkarte behalten. Dieser PC gilt als "Spiel", wenn Windows ein Vollbildspiel meldet oder wenn ein anderes Programm die 3D-Engine der Grafikkarte etwa 10 Sekunden lang zu 40 % oder mehr auslastet – so zählen auch Spiele im Fenster oder im randlosen Fenster. Etwa 30 Sekunden nach Ende der Last wird nicht mehr mitgezählt. Sind die Grafikkontren auf deinem PC nicht verfügbar, wird nur die Vollbildprüfung verwendet. Der Laptop wechselt dann so auf die Fallback-Option, wie es in seinen eigenen Einstellungen festgelegt ist.

### Benachrichtigungen

Eine Windows-Benachrichtigung erscheint, wenn ein neues Gerät gekoppelt wird und wenn sich ein Gerät über das Relay von unterwegs verbindet. Du schaltest sie aus über **Einstellungen > Benachrichtigungen > Ein Gerät koppelt sich oder verbindet sich von unterwegs**.

### Daten

Nutzungszahlen sind reine Zählwerte (Anfragen und Tokens pro App pro Tag, 7 Tage werden aufbewahrt). Es werden keine Prompt- oder Antworttexte gespeichert.
**Entfernen** löscht die Nutzungsdatei dieses Geräts und sonst nichts.

---

## 11. Modellsteuerung und zwei Modelle gleichzeitig

Standardmäßig verwendet ein gekoppelter Laptop das Modell, das auf diesem PC geladen ist. Du kannst einem Gerät aber mehr erlauben.

### Modellsteuerung

**Einstellungen > Andere Geräte**, in der Zeile des Geräts: **Modellsteuerung** (Standard: Aus). Ist sie aktiv, kann der Laptop:
- installierte Modelle auf diesem PC laden und entladen,
- wählen, wo ein Modell läuft (Automatisch, Grafikkarte, Systemspeicher oder Nur Prozessor),
- wählen, welches der Modelle auf diesem PC jede seiner eigenen Apps verwendet.

Es kann nie Modelle herunterladen, entfernen, prüfen oder importieren, Einstellungen ändern oder deine Dateien antasten – mit Freigabe oder ohne.
Schaltest du es aus, wird der nächste Aufruf des Geräts abgelehnt. Entfernst du das Gerät, entfällt die Freigabe, und eine erneute Kopplung stellt sie nicht
wieder her.

Der PC zeigt, wer was geladen hat: „Geladen von <device>: <model> (Grafikkarte)“. **Zurücknehmen** (auf der Karte und in den Einstellungen)
entlädt das Modell, das ein Gerät geladen hat. Die eigene Auswahl auf diesem PC kommt zurück und wird beim nächsten Aufruf geladen.

### Zwei Modelle gleichzeitig

Mit der Modellsteuerung darf ein Laptop auf diesem PC ein zweites Modell geladen halten, zum Beispiel eines auf der Grafikkarte und eines im
Systemspeicher.
- Dein eigenes Modell bleibt im ersten Slot. Das Modell eines Geräts kommt in den zweiten Slot, damit verdrängt das Gerät dein
  Modell nie, nur um sein eigenes zu bekommen.
- Jeder Slot hat seine eigene Warteschlange, sodass zwei Modelle gleichzeitig antworten können. Ein Aufruf, der das zweite Modell nennt, geht an dieses; alles andere geht an dein eigenes.
- Vor dem Laden prüft der Host, was der andere Slot bereits belegt, und rechnet das gegen deine Grenzen ab. Ein zweites Modell, das nicht passt, wird abgelehnt („nicht genug Speicher“). Nichts wird stillschweigend beendet.
- Deine eigenen Entscheidungen gewinnen immer. Wenn du ein anderes Modell auswählst, eines entlädst oder dein eigenes Modell den Speicher braucht, wird das Modell des Geräts beendet und das Gerät informiert.
- Ein zweites Modell eines Geräts bleibt nie für immer geladen; es wird wie jedes anderen entladen, wenn es im Leerlauf ist.
- **Nur Prozessor** führt ein Modell ohne Grafikebenen aus und nutzt dafür etwa die Hälfte des Prozessors, zum Beispiel ein Hilfsmodell auf dem Prozessor, während ein anderes die Grafikkarte nutzt.

[screenshot: Seite „Modelle“ mit zwei Modellen, die von verschiedenen Besitzern geladen wurden]

### Geräte dürfen Modelle ersetzen

**Einstellungen > Andere Geräte > Geräte dürfen Modelle ersetzen** (Standard: Aus). Aus: Ein Gerät kann kein Modell entladen, das deine eigenen Apps verwenden. Ein: Das kann es, und deine Apps laden ihr Modell beim nächsten Aufruf erneut. Bei zwei Geräten behält das erste, das lädt, sein Modell.

---

## 12. Deinen Heim-PC vom Laptop aus nutzen (Clientmodus)

Der Clientmodus sorgt dafür, dass Portal AI Host auf einem Laptop die KI eines anderen PCs von dir nutzt, statt selbst ein Modell auszuführen. Die Apps auf dem Laptop funktionieren wie gewohnt.

### Einrichtung

1. Aktiviere auf dem Heim-PC **Anderen Geräten die Nutzung der KI dieses PCs erlauben** und klicke auf **Gerät koppeln** ([Abschnitt 9](#9-andere-geräte-die-ki-dieses-pcs-nutzen-lassen)). Klicke auf **Link kopieren** und schicke den Link an den Laptop.
2. Öffne auf dem Laptop **Einstellungen > Heim-PC** (oder wähle im Willkommensfenster **Meinen Heim-PC verwenden**).
3. Wähle bei **Wo die KI läuft** die Option **Meinen Heim-PC verwenden**. Es öffnet sich ein Fenster **Meinen Heim-PC verwenden**. Füge den Link mit **Link einfügen** ein, klicke auf **Weiter**, prüfe den PC-Namen und den Fingerprint und klicke dann auf **Koppeln**. Gib dem Laptop einen Namen.
4. Start zeigt jetzt den Namen des PCs und einen Status an: **Verbunden - Heimnetzwerk**, **Verbunden - über Relay**, **Verbindung wird hergestellt...** oder **Nicht erreichbar**.

[screenshot: das Kopplungsfenster auf dem Laptop]

### Einstellungen (Einstellungen > Heim-PC)

| Einstellung | Auswahl | Standard |
|---|---|---|
| Wo die KI läuft | Dieser PC / Meinen Heim-PC verwenden | Dieser PC |
| Wenn der Heim-PC nicht erreichbar ist | **Keines** (Apps nutzen ihre eigene eingebaute KI) / **Modell dieses Laptops verwenden** (wird bei Bedarf geladen) | Keines |
| Verbindung von unterwegs | **Automatisch** / **Manuell** (dann gilt der Schalter **Relay verwenden** nur für diese Sitzung und wird zurückgesetzt, wenn die App geschlossen wird) | Automatisch |

- Das erste Mal, wenn der Heim-PC nicht erreichbar ist, wirst du einmal nach deinem Wunsch gefragt; du kannst es hier jederzeit wieder ändern.
- **PC koppeln** koppelt erneut; **Kopplung aufheben** vergisst den PC (Modelle und Downloads bleiben, wie sie sind); **PC wechseln** (auf Start) öffnet diese Einstellungen; **KI hier ausführen** (auf Start) beendet den Clientmodus und behält die gespeicherte Kopplung bei.
- Wenn der Heim-PC die Modellsteuerung freigegeben hat, erscheint **Modelle auf <PC-Name>** mit den Schaltflächen Laden, Entladen und Platzierung sowie **PC-Modell für jede App**. Ohne diese Freigabe zeigt die Seite: „Bitte den Besitzer von <PC-Name> bitten, die Modellsteuerung für diesen Laptop zu aktivieren“.
- Ein Laptop im Clientmodus nimmt keine Verbindungen von anderen Geräten an und kann nicht als Zwischenstation zu deinem Heim-PC dienen.

### Was mit den eigenen Modellen dieses Laptops passiert

Beim Wechsel in den Clientmodus wird das geladene Modell des Laptops entladen, um Speicher freizugeben. Modelldateien, Downloads und der Modellordner bleiben unberührt. Beim Verlassen wird das Modell wieder geladen, sobald du es anforderst.

### Fehlerbehebung

- **Nicht erreichbar:** Prüfe, ob der Heim-PC eingeschaltet ist und im selben Netzwerk hängt, oder aktiviere den Relay.
- **„Dieser Laptop wurde vom PC entfernt“:** Der Heim-PC hat ihn entfernt. Wähle **Erneut koppeln**.
- **„Die Identität von <PC> hat sich geändert“:** Das Zertifikat des PCs stimmt nicht mehr mit dem überein, was der Laptop gespeichert hat. Wenn du das nicht erwartet
  hast, koppel nicht erneut. Andernfalls hebe die Kopplung auf und koppel dann erneut.
- **Koppeln von unterwegs schlägt fehl:** Koppel zuerst einmal zu Hause; der Koppelungslink muss auf eine Adresse in deinem Heimnetzwerk zeigen.
- **Pausiert, Ruhezeiten, ein laufendes Spiel oder ein aufgebrauchtes Tageslimit:** Der PC teilt dem Laptop den Grund mit; der Laptop greift auf seine Ersatzlösung zurück.

**Wo es gespeichert ist:** Der Laptop legt seine Kopplung im Datenordner des Hosts unter `client\` ab. Der Geräteschlüssel und die Token sind
vor anderen Windows-Benutzern geschützt. **Kopplung aufheben** entfernt sie. Sicherungen des Ordners lassen sich bei einem anderen Windows-Benutzer nicht wiederherstellen.

---

## 13. Von unterwegs: das Relay und der Relay-Zugriffsschlüssel

Das Relay ermöglicht es einem gekoppelten Gerät, deinen PC von überall aus zu erreichen. **Einstellungen > Andere Geräte > Diesen PC auch von unterwegs erreichen.**

- Dein PC verbindet sich mit einem kleinen Relay-Dienst. Das Relay gibt nur verschlüsselte Bytes weiter, die es selbst nicht lesen kann, und speichert keine Inhalte. Jedes Gerät muss weiterhin gekoppelt sein und signiert jede Anfrage.
- Die Statuszeile zeigt **Von unterwegs erreichbar**, **Nur im Heimnetzwerk**, **Verbindung mit dem Relay wird hergestellt...** oder **Relay nicht erreichbar**.
- Es läuft über den üblichen Web-Port, deshalb erlauben es die meisten Firmennetzwerke.
- **Geräte des Arbeitgebers:** Arbeitsinhalte landen dann auf deinem privaten PC. Prüfe zuerst die Regeln deines Arbeitgebers.

### Relay-Zugriffsschlüssel

**Einstellungen > Andere Geräte > Relay-Zugriffsschlüssel** (Standard: aus). Wenn er aktiviert ist, können nur Geräte, die mit dem im Koppelcode enthaltenen Schlüssel gekoppelt wurden, diesen PC über das Relay erreichen. So verhindern Sie, dass Fremde die Relay-Slots für deinen PC aufbrauchen.

- Aktiviere ihn **vor dem Koppeln**. Geräte, die vorher gekoppelt wurden, müssen erneut gekoppelt werden, um das Relay zu nutzen (das Heimnetzwerk funktioniert weiterhin).
- Mit **Neuer Schlüssel** wird nach einer Bestätigung ein frischer Schlüssel erzeugt. Jedes gekoppelte Gerät muss erneut gekoppelt werden, um das Relay zu nutzen; zu Hause ändert sich nichts. Das Entfernen eines Geräts ändert den Schlüssel nicht – verwende deshalb **Neuer Schlüssel**, nachdem du ein Gerät entfernt hast, dem du nicht traust.
- Kann die Schlüsseldatei nicht verwendet werden, bleibt das Relay lieber aus als offen, und das Heimnetzwerk funktioniert weiterhin. Eine beschädigte Schlüsseldatei wird unter einem Namen mit `.bad` beiseitegelegt und nie überschrieben.
- Lässt sich der Schalter nicht eingeschaltet lassen, muss möglicherweise der Relay-Dienst auf der anderen Seite aktualisiert werden. Schalte den Schalter einfach wieder aus.

**Grenzwerte:** Das Relay begrenzt, wie schnell und wie viel ein Gerät senden kann, damit ein einzelnes Gerät den Dienst nicht überflutet. Im normalen Betrieb liegst du weit unter diesen Grenzwerten.

---

## 14. Datenschutz und Absturzberichte

- **Keine Analysen und kein Nutzungs-Tracking.** Nur ein Absturzbericht kann deinen PC verlassen, und nur wenn du ihn aktiviert lässt.
- **Deine Texte bleiben auf deinen Geräten.** Prompts und Antworten werden nie vom Host gespeichert oder protokolliert. In den Logs stehen nur Anzahl,
  Zeitangaben und Zustände.
- **Absturzberichte sind standardmäßig aktiviert, und du kannst sie ausschalten.** Wenn das Fenster oder der Hintergrund-Host abstürzt, hilft uns ein kurzer
  Bericht, das zu beheben. Du kannst es jederzeit unter **Einstellungen > Datenschutz > Absturzberichte senden** ausschalten; das stoppt sofort. Das
  Willkommensfenster bietet dieselbe Wahl, standardmäßig aktiviert, bevor überhaupt etwas gesendet wird.
  - **Gesendet:** die Fehlerart und der Ort, an dem sie aufgetreten ist (Funktions- und Modulnamen), die App- und Windows-Versionen, ob es ein Store-Build
    ist und ob der Fehler vom Fenster oder vom Host kam.
  - **Nie gesendet:** Prompts oder Antworten, alles, was du eingibst, Dateinamen oder Ordnerpfade, deinen Computer- oder Benutzernamen, welche Apps den Host
    nutzen, oder deine IP-Adresse. Fehlertexte werden verworfen.
  - **90 Tage gespeichert**, danach gelöscht.
  - **Gesendete Daten** (Einstellungen > Datenschutz) öffnet die Datenschutzseite.
- **Alles ist verschlüsselt**, wenn es diesen PC zu einem deiner anderen Geräte verlässt.
- **Datenschutzerklärung:** Info > **Datenschutzerklärung**.
- Fragen oder die Bitte, einen Bericht zu löschen: mindthaapp@gmail.com.

[screenshot: Einstellungen > Datenschutz mit dem Schalter für Absturzberichte]

---

## 15. Wo deine Daten gespeichert sind, Sicherung und Entfernen

Alles liegt im eigenen Datenordner der App. **Info > Datenordner öffnen** öffnet ihn.

| Was | Wo (im Datenordner) | Sichern? |
|---|---|---|
| Heruntergeladene Modelle | `models\` oder `Portal AI Host Models\` in dem Ordner, den du in den Einstellungen gewählt hast | Optional. Du kannst sie erneut herunterladen. Sie sind groß. |
| Einstellungen | `settings.json` | Ja |
| Zugelassene Apps und ihre Tokens | Der App-Speicher des Hosts | Nicht mitnehmbar (für deinen Windows-Benutzer geschützt) |
| Gekoppelte Geräte, Limits, Nutzungsstatistiken | Der Gerätespeicher des Hosts und eine kleine Statistikdatei pro Gerät | Nicht mitnehmbar |
| Laptop-Kopplung (Client-Modus) | `client\` | Nicht mitnehmbar. Auf einem neuen PC erneut koppeln. |
| Protokolle | `logs\` (rotierend, begrenzt auf 10 MB) | Nein |
| Discovery-Datei für Apps | `discovery\host.json` | Nein |

**Sichern:** Beende Portal AI Host und kopiere dann den Datenordner. Einstellungen und Modelle kannst du wiederherstellen,
indem du sie zurückkopierst. App-Berechtigungen, Gerätekopplungen und Tokens sind für deinen Windows-Benutzer und deinen
PC geschützt. Auf einem neuen PC erlaubst du also die Apps und koppelst die Geräte erneut.

**Entfernen:**
- *Ein Modell:* **Modelle > Entfernen**. Es werden nur die Dateien gelöscht, die der Host heruntergeladen hat.
- *Reste:* **Modelle > Speicherplatz freigeben**.
- *Ein Gerät:* **Entfernen** (Geräte an diesem PC) oder **Entfernen** (Einstellungen).
- *Den Zugriff einer App:* **Zugriff entfernen** (Geräte und Apps).
- *Alles:* Deinstalliere die App. Ein eigener Modellordner, den du gewählt hast, bleibt bestehen; lösche seinen
  `Portal AI Host Models`-Ordner selbst, wenn du ihn loswerden willst.

Die App löscht nie etwas, das sie nicht selbst erstellt hat, überschreibt deine Dateien nie, und ein Modell, das du selbst
hinzugefügt hast, wird nur als die Kopie des Hosts entfernt (deine Originaldatei bleibt unberührt).

---

## HomeLab: laufen meine Heimdienste?

Der Tab HomeLab ist ein schreibgeschütztes Statusboard für die Server und Geräte, die du zu Hause betreibst, zum Beispiel einen Media-Server oder ein NAS. Er prüft nur, ob jedes davon antwortet. Er startet, stoppt oder verändert nichts darauf.

- **Dienst hinzufügen** erwartet einen Namen, optional eine Gruppe, die Art der Prüfung und die Adresse. Für eine Webseitenprüfung brauchst du eine http://- oder https://-Adresse. Für eine Portprüfung brauchst du einen Port. Eine Ping-Prüfung greift auf den Port zurück, wenn Ping blockiert ist.
- Jede Karte zeigt einen Punkt und ein Wort (Erreichbar, Langsam, Antwortet nicht, Pausiert, Noch nicht geprüft). Bewege den Zeiger über eine Karte, um die Antwortzeit und den Zeitpunkt der letzten Erreichbarkeit zu sehen. Drücke Enter auf einer Karte, um sie zu bearbeiten, Delete, um sie zu entfernen (du wirst vorher gefragt), Alt+Up und Alt+Down, um sie zu verschieben.
- Dienste werden etwa einmal pro Minute geprüft, jeweils einige auf einmal, mit einem Timeout von 5 Sekunden. Ein Dienst gilt als "Antwortet nicht", wenn zwei Prüfungen hintereinander fehlschlagen. Du bekommst eine Benachrichtigung pro Ausfall, und die Prüfungen pausieren, solange ein Spiel oder eine App im Vollbildmodus läuft.
- Standardmäßig werden nur Adressen in deinem Heimnetzwerk akzeptiert. Für eine öffentliche Adresse setze ein Häkchen bei "Diese Adresse liegt außerhalb meines Zuhauses".
- Die Liste wird in homelab.json im Datenordner des Hosts gespeichert. Sie enthält niemals Passwörter oder Token; eine Datei, die solche enthält, wird nicht gelesen, und der Tab weist darauf hin.

## 16. Tastenkombinationen

| Tasten | Aktion |
|---|---|
| Ctrl+1 | Start |
| Ctrl+2 | Modelle |
| Ctrl+3 | Geräte und Apps |
| Ctrl+4 | Geräte dieses PCs |
| Ctrl+5 | Ausprobieren |
| Ctrl+, | Einstellungen |
| F1 | Info |
| Ctrl+Enter | Fragen, bei Ausprobieren |
| Esc | Schließt Neuerungen oder einen Dialog |

Die Liste findest du auch im App-Menü > **Tastenkombinationen**.

Darstellung: **Einstellungen > Darstellung** bietet Design (Standard: deine Windows-Einstellung), Fenstermaterial (Mica), Ecken
(abgerundet), Dichte (Standard), Textgröße (Normal) und Animationen (Windows folgen). Windows-Hoher Kontrast verwendet immer
einfarbige Systemfarben.

---

## 17. Fehlerbehebung und FAQ

**Der Host meldet, dass er nicht läuft.** Drücke **Portal AI Host starten** auf der Seite Start. Wenn er nicht startet, starte
den PC neu; falls das auch nicht hilft, installiere ihn aus dem Store neu.

**„Ein anderer Windows-Benutzer auf diesem PC führt Portal AI Host bereits aus.“** Bitte diesen Benutzer, es zu beenden,
oder melde dich mit seinem Konto an.

**Die Antworten sind langsam.** Siehe Abschnitt 7. Ein Modell, das zu groß für deinen Grafikspeicher ist, läuft
teilweise auf dem Prozessor.

**Eine App meldet, dass keine KI verfügbar ist.** Prüfe, ob die App die Berechtigung hat (Geräte und Apps), ob sie nicht
pausiert ist und ob ein Modell installiert ist, das nicht zu groß für den PC ist.

**Die erste Antwort ist langsam, die späteren sind schnell.** Das Modell hat sich ausgeruht. Es wird erst bei der ersten
Anfrage geladen. Wähle in Einstellungen > Allgemein **Das Modell geladen halten**, um das zu vermeiden.

**Werden meine Daten irgendwohin gesendet?** Nein. Eingaben und Antworten bleiben auf deinen Geräten. Nur Absturzberichte
können deinen PC verlassen (Abschnitt 14), und du kannst sie abschalten.

**Kann ich es ohne Internet nutzen?** Ja, sobald ein Modell heruntergeladen ist.

**Kostet es etwas?** Nein.

**Welches Modell soll ich wählen?** Das empfohlene. Nimm ein kleineres, wenn dein PC träge wirkt, und ein größeres, wenn
du bessere Antworten möchtest und genug Speicher hast.

**Hängt der Download bei „Download wird geprüft“ fest?** Warte. Große Dateien brauchen eine Minute zum Prüfen.

**Die Kopplung meldet „zu viele Geräte“.** Das Limit liegt bei 16 Geräten. Entferne eines.

**Wo ist das Symbol im Infobereich?** Klicke auf den Pfeil neben der Uhr, um ausgeblendete Symbole anzuzeigen.

Wenn du weiterhin nicht weiterkommst, öffne **Info > Version kopieren**, schreibe dann an mindthaapp@gmail.com und füge
die Version in deine Nachricht ein.

---

## 18. Kommt später

Diese Funktionen sind geplant und in der App noch nicht enthalten.

- **Modellkategorien auf der Seite „Modelle":** gruppiert nach Aufgabe (Chat und Schreiben, Programmierung, Reasoning, Bildanalyse, Embeddings, Sprache)
  mit Filtern und Suche.
- **Die Auswahl, welches Modell antwortet,** und Modelle, die sich gegenseitig um Hilfe bitten, in AI Portal.
- **macOS-Version.**

---

## 19. Support

- **Feedback und Ideen:** Info > **Feedback senden oder Idee vorschlagen**.
- **Fragen zu Support und Datenschutz:** mindthaapp@gmail.com.
- **Version:** Die Info zeigt sie an, und **Version kopieren** legt sie für deine Nachricht in die
  Zwischenablage.
- **Lizenzen:** Portal AI Host enthält llama.cpp (MIT-Lizenz), das die Modelle auf deinem PC
  ausführt. Die Modelle werden unter ihren eigenen Lizenzen heruntergeladen (Apache 2.0 oder MIT).
  Siehe Info.
