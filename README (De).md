# MicMute 2

**Version:** v2.2.0  
**Letzte Änderung:** 26.12.2026  
**Autor:** reaperhammer

MicMute 2 ist ein extrem leichtgewichtiges (~113 KB) Windows-System-Tray-Tool ohne externe Abhängigkeiten, mit dem sich das Mikrofon blitzschnell und absolut Anti-Cheat-sicher stummschalten oder aktivieren lässt. Es bietet ein modernes **Windows 11 Fluent Control Center**, direkte 2-Wege-Synchronisierung mit Windows Core Audio, globale Hotkeys und optionales akustisches Feedback.

![mic-on-off](https://github.com/user-attachments/assets/5277a8af-3598-4b3c-a46c-df598fce5b6c)

---

## Funktionen
- **Windows 11 Fluent Control Center & Modernes Tray-Menü**: Dunkles, helles und automatisches System-Design mit abgerundeten Karten, sofort wirksamen Schaltern, High-DPI-Skalierung und einer **Live-Mikrofon-Statuskarte** inklusive Gerätename und Echtzeit-Eingangspegelanzeige (nur bei geöffnetem Fenster aktiv — 0 % CPU-Last im Hintergrund).
- **Anti-Cheat-sichere Core Audio (WASAPI) Integration**: Schaltet Mikrofone direkt auf Betriebssystemebene stumm/aktiv, statt Fensternachrichten (`WM_APPCOMMAND`) zu senden — 100 % sicher mit Kernel-Anti-Cheat-Systemen und voll kompatibel mit modernen Windows-11-Apps.
- **Flexible Mikrofon-Auswahl**: Steuert wahlweise das **Standardmikrofon (System + Kommunikation)** gemeinsam (hält Spiele sowie Discord/Teams synchron), **Alle aktiven Mikrofone** gleichzeitig oder ein **gezielt ausgewähltes Mikrofon**.
- **Live-2-Wege-Synchronisierung mit Windows**: Externe Änderungen (z. B. über `Win+Alt+K`, die Windows-Soundeinstellungen, Headset-Tasten oder beim An-/Abstecken von USB-/Bluetooth-Mikrofonen) aktualisieren Tray-Icon und Control Center sofort.
- **Globaler Hotkey mit Wiederholschutz & Konflikterkennung**: Unterstützt `F1`–`F24` (Standard: `F13`) sowie `Ctrl` / `Shift` / `Alt`-Kombinationen mit `MOD_NOREPEAT` (kein versehentliches Dauer-Umschalten beim Halten der Taste) und warnt direkt, falls eine andere App die Kombination bereits belegt.
- **Sound-Feedback-Schalter & Vorschau**: Optionale `mic_on.wav` / `mic_off.wav` Signaltöne mit Schalter und **▶ Test**-Button direkt im Control Center (kein ungewollter Ton beim Programmstart).
- **Autostart mit Windows & Einzelinstanz-Schutz**: Optionaler Start bei der Windows-Anmeldung (nutzt `HKCU\...\Run` im Standardmodus bzw. automatisch eine geplante Aufgabe mit höchsten Rechten, wenn MicMute als Administrator läuft). Ein erneuter Start von `MicMute2.exe` öffnet direkt das Control Center der laufenden Instanz.
- **Flexibles Klick-Verhalten & Live-Sprachwechsel**: Einfach- oder Doppelklick auf das Tray-Icon zum Umschalten (Mittelklick öffnet das Control Center) sowie sofortiger Wechsel zwischen **Deutsch** und **Englisch**.

---

## Voraussetzungen
- Windows 10 oder Windows 11 (getestet unter Windows 11 25H2; kompatibel ab Windows 7)
- Integriertes .NET Framework 4.x (unter Windows 10/11 bereits vorinstalliert — kein `.NET SDK` erforderlich)
- Optional im selben Ordner wie `MicMute2.exe`:
  - `mic_on.ico` und `mic_off.ico` (Multi-Resolution Tray-Icons; falls nicht vorhanden, erzeugt MicMute automatisch scharfe Vektor-Fallback-Icons)
  - `mic_on.wav` und `mic_off.wav` für akustisches Feedback (siehe [Sound-Feedback](#sound-feedback))

---

## Installation

### Option A: Fertiges Release-Paket (Empfohlen)
1. Lade `micmute.zip` von den [GitHub Releases](https://github.com/reaperhammer/micmute/releases) herunter.
2. Entpacke das Archiv in einen beliebigen Ordner (z. B. `C:\MicMute`).
3. Starte **`MicMute2.exe`**.

### Option B: Selbst aus dem Quellcode kompilieren (Kein SDK nötig)
1. Klone oder lade dieses Repository herunter.
2. Starte **`buildme.bat`** per Doppelklick (verwendet den in Windows integrierten `.NET Framework` `csc.exe`-Compiler — kein Visual Studio oder `.NET SDK` nötig).
3. Starte **`micmute\MicMute2.exe`**.

> [!IMPORTANT]
> **Anti-Cheat-Sicherheit & Ausführung als Administrator**
> MicMute 2 nutzt die native Windows Core Audio API (WASAPI), um das Mikrofon auf Betriebssystemebene stummzuschalten. Dadurch besteht **kein Risiko** durch Anti-Cheat-Software (Vanguard, Easy Anti-Cheat, BattlEye usw.), da keinerlei Code oder Nachrichten in Spielfenster injiziert werden.
>
> Wenn Sie jedoch ein Spiel spielen, das **als Administrator** ausgeführt wird (z. B. *Naraka: Bladepoint*), müssen Sie `MicMute2.exe` ebenfalls **als Administrator ausführen** (im Control Center erscheint dann das `ADMIN`-Abzeichen). Dies liegt an der Windows **UIPI** (User Interface Privilege Isolation), die verhindert, dass Standardprogramme globale Hotkeys (`RegisterHotKey`) empfangen, solange ein Administrator-Fenster im Vordergrund ist. Aktivieren Sie im Admin-Modus die Option **Mit Windows starten**, legt MicMute automatisch eine geplante Anmeldeaufgabe (`MicMute2_Autostart`) mit höchsten Rechten an.

---

## Bedienung & Konfiguration

### Control Center öffnen
Alle Änderungen werden **sofort übernommen** — ohne umständlichen Speichern/Abbrechen-Dialog:
- **Rechtsklick** auf das Tray-Icon → **Control Center öffnen...**
- **Mittelklick** auf das Tray-Icon
- **`MicMute2.exe`** erneut starten, während es bereits läuft (oder mit `MicMute2.exe --settings` aufrufen)

### Konfigurationsdatei
Alle Einstellungen sowie der letzte Mikrofonstatus werden automatisch in **`MicMuteConfig.txt`** im selben Verzeichnis wie `MicMute2.exe` gespeichert. Bestehende Konfigurationsdateien aus `v2.1.x` werden nahtlos übernommen.

---

## Sound-Feedback

MicMute kann beim Stummschalten und Aktivieren kurze Audiosignale abspielen — ideal für Makro-Pads oder QMK/VIA-Tastaturen (z. B. mit einer Taste auf `F13`), um im Spiel eine sofortige akustische Bestätigung zu erhalten.

- Lege `mic_on.wav` (aktiviert) und `mic_off.wav` (stumm) in denselben Ordner wie `MicMute2.exe`.
- Das Sound-Feedback lässt sich jederzeit im Control Center ein-/ausschalten und über **▶ Test** probehören.
- **Format**: 16-Bit PCM `.wav` (z. B. 22.05 kHz, 24 kHz, 44.1 kHz oder 48 kHz, Mono oder Stereo, empfohlen unter 2 Sekunden).
- **Lizenzhinweis zu den Beispiel-Audiodateien**: Die mitgelieferten Beispiel-WAVs wurden mit [Mistral Voxtral TTS](https://mistral.ai/news/voxtral) erstellt und stehen unter **CC BY-NC 4.0** (kostenlos für private und nicht-kommerzielle Open-Source-Nutzung; für kommerzielle Produkte bitte eigene WAV-Dateien verwenden).

---

## Unterstützung

Wenn dir dieses Projekt weiterhilft, kannst du die laufende Open-Source-Entwicklung von **Avici Labs NZ** optional auf Ko-fi unterstützen:

[![Support on Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20Avici%20Labs%20NZ-F97316?style=flat-square&logo=ko-fi&logoColor=white&labelColor=0F172A)](https://ko-fi.com/avicilabs)

---

## Danksagung & Referenzen

MicMute 2 entstand ursprünglich als Fork von **[rjcncpt/micmute](https://github.com/rjcncpt/micmute)** von René Jansen (Einstellungs-UI und globale Hotkey-Unterstützung), das wiederum auf dem ursprünglichen MicMute-Konzept von **AveYo** basiert (nicht mehr auf GitHub verfügbar).

Inzwischen hat sich das Projekt zu einem eigenständigen Windows Core Audio (WASAPI)-Tool mit Windows-11-Fluent-Control-Center, 2-Wege-Synchronisierung, Live-Eingangspegelanzeige und Sound-Feedback weiterentwickelt. Vielen Dank an **rjcncpt** und **AveYo** für die ursprüngliche Idee und Grundlage.

---

## Lizenz
Der Quellcode dieses Projekts steht unter der **[MIT-Lizenz](LICENSE)** (die mitgelieferten Voxtral-TTS-Audiodateien stehen wie oben beschrieben unter **CC BY-NC 4.0**).
