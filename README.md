# MicMute 2

**Version:** v2.2.0  
**Last Updated:** 2026-12-26  
**Author:** reaperhammer

MicMute 2 is a lightweight (~113 KB), zero-dependency Windows system tray utility for instant, anti-cheat-safe microphone control. It features a modern **Windows 11 Fluent Control Center**, live 2-way synchronization with Windows Core Audio, configurable global hotkeys, and optional audio feedback cues.

<img width="366" height="122" alt="Tray Icon" src="https://github.com/user-attachments/assets/77b65a60-e687-4b6f-84f0-29c0e3754cc3" />

---

## Features
- **Windows 11 Fluent Control Center & Themed Tray Menu**: Custom-rendered Dark, Light, and Auto-System theme UI with rounded cards, instant-apply pill switches, High-DPI scaling, and a **Live Microphone Hero Card** showing the active device and a real-time input level meter (active only while the window is open — 0% background CPU in the tray).
- **Anti-Cheat Safe Core Audio (WASAPI) Integration**: Controls microphone endpoints directly at the OS audio layer instead of injecting `WM_APPCOMMAND` window messages — 100% safe alongside kernel anti-cheats and fully compatible with modern Windows 11 apps.
- **Flexible Microphone Targeting**: Target the **Default Microphone (System + Communications)** together (keeping games and Discord/Teams in sync), **All Active Microphones** at once, or a **specific microphone**.
- **Live 2-Way Windows Sync**: External mute changes (e.g., Windows `Win+Alt+K`, Sound Settings, headset mute buttons) and USB/Bluetooth device hotplug events automatically update MicMute's tray icon and Control Center in real time.
- **Global Hotkey with Anti-Repeat & Conflict Detection**: Supports `F1`–`F24` (default `F13`) and `Ctrl` / `Shift` / `Alt` combinations using `MOD_NOREPEAT` so holding a key never rapid-toggles, with an inline warning if another app already owns the shortcut.
- **Sound Feedback Toggle & Preview**: Optional `mic_on.wav` / `mic_off.wav` audio cues with an in-app toggle switch and **▶ Test** preview button (never plays unsolicited audio on app startup).
- **Start with Windows & Single-Instance Wake**: Optional logon autostart (uses `HKCU\...\Run` in standard mode, or an elevated Scheduled Task when running as Administrator so UIPI hotkeys work right after boot). Launching `MicMute2.exe` while already running opens the Control Center instead of spawning duplicate icons.
- **Flexible Tray Click & Bilingual UI**: Single-click or double-click tray toggling (middle-click opens the Control Center) and instant live switching between **English** and **German**.

---

## Requirements
- Windows 10 or Windows 11 (tested on Windows 11 25H2; compatible with Windows 7+)
- Built-in .NET Framework 4.x (pre-installed on Windows 10/11 — no `.NET SDK` or runtime download needed)
- Optional alongside `MicMute2.exe`:
  - `mic_on.ico` and `mic_off.ico` (multi-resolution tray icons; built-in vector fallback icons are generated automatically if missing)
  - `mic_on.wav` and `mic_off.wav` for audible mute/unmute confirmation (see [Sound Feedback](#sound-feedback))

---

## Installation

### Option A: Pre-built Release (Recommended)
1. Download `micmute.zip` from [GitHub Releases](https://github.com/reaperhammer/micmute/releases).
2. Extract the folder anywhere (e.g., `C:\MicMute`).
3. Run **`MicMute2.exe`**.

### Option B: Build from Source (Zero SDK Required)
1. Clone or download this repository.
2. Double-click **`buildme.bat`** (uses the built-in Windows `.NET Framework` `csc.exe` compiler — no Visual Studio or `.NET SDK` required).
3. Run **`micmute\MicMute2.exe`**.

> [!IMPORTANT]
> **Anti-Cheat Safety & Running as Administrator**
> MicMute 2 uses the native Windows Core Audio API (WASAPI) to mute/unmute your microphone at the OS endpoint level. It is 100% safe to use alongside kernel anti-cheat software (Vanguard, Easy Anti-Cheat, BattlEye, etc.) because it never hooks processes or sends synthetic window messages to games.
>
> However, if you play a game that runs **as Administrator** (common for titles like *Naraka: Bladepoint*), you must also run `MicMute2.exe` **as Administrator** (an `ADMIN` badge will appear in the Control Center header). This is due to Windows **UIPI** (User Interface Privilege Isolation), which blocks standard-privilege apps from receiving global hotkeys (`RegisterHotKey`) while an elevated game window has focus. When **Start with Windows** is toggled on while elevated, MicMute automatically creates an elevated logon Scheduled Task (`MicMute2_Autostart`) so you don't have to approve UAC prompts on every boot.

---

## Usage & Configuration

### Opening the Control Center
Every setting applies **instantly** — there is no modal Save/Cancel dialog:
- **Right-click** the tray icon → **Open Control Center...**
- **Middle-click** the tray icon
- Run **`MicMute2.exe`** again while it is already running (or launch `MicMute2.exe --settings`)

### Configuration File
All settings and the last known mute state are saved automatically in **`MicMuteConfig.txt`** in the same directory as `MicMute2.exe`. Existing `v2.1.x` config files upgrade automatically.

---

## Sound Feedback

MicMute can play short audio cues when muting or unmuting — ideal for macro pads or QMK/VIA custom keyboard layers (such as mapping a numpad key to `F13`) so you get instant audible confirmation in-game.

- Place `mic_on.wav` (unmuted) and `mic_off.wav` (muted) in the same folder as `MicMute2.exe`.
- Toggle **Sound feedback (WAV cues)** on or off anytime in the Control Center, or click **▶ Test** to preview.
- **Format**: Standard 16-bit PCM `.wav` (e.g., 22.05 kHz, 24 kHz, 44.1 kHz, or 48 kHz, mono or stereo, recommended under 2 seconds).
- **Sample Audio Licensing**: The bundled sample `.wav` cues were generated with [Mistral Voxtral TTS](https://mistral.ai/news/voxtral), whose output is licensed under **CC BY-NC 4.0** (free for personal and non-commercial open-source use; replace with your own WAV files for commercial products).

---

## Support

If this project saved you time, you can optionally support ongoing open-source work by **Avici Labs NZ** on Ko-fi:

[![Support on Ko-fi](https://img.shields.io/badge/Ko--fi-Support%20Avici%20Labs%20NZ-F97316?style=flat-square&logo=ko-fi&logoColor=white&labelColor=0F172A)](https://ko-fi.com/avicilabs)

---

## Acknowledgements & References

MicMute 2 originally started as a fork of **[rjcncpt/micmute](https://github.com/rjcncpt/micmute)** by René Jansen (who added the settings UI and global hotkey support), which itself built on the original MicMute concept by **AveYo** (no longer available on GitHub).

It has since evolved into a standalone Windows Core Audio (WASAPI) utility with a Windows 11 Fluent Control Center, 2-way OS synchronization, live input metering, and sound feedback. Many thanks to both **rjcncpt** and **AveYo** for the original inspiration and foundation.

---

## License
The source code of this project is licensed under the **[MIT License](LICENSE)** (bundled Voxtral TTS `.wav` audio samples are **CC BY-NC 4.0** as noted above).
