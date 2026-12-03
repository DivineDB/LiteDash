# LiteDash

A lightweight, wallpaper-adaptive desktop sidebar widget for Windows 10/11 — built as a single standalone `.exe` (~45 KB, ~25–35 MB RAM) with zero external runtime dependencies.

## Features
- **Wallpaper-Adaptive Smoked Glass:** Automatically samples your current Windows wallpaper and adjusts the panel tint and accent color with guaranteed text contrast.
- **Native Windows Blur:** Uses DWM Acrylic / Blur-Behind and stays pinned cleanly on your desktop without cluttering the taskbar.
- **Clock, Date & Greeting:** Clean `SF Pro Display` / `Segoe UI` typography with time-of-day greeting.
- **Live Weather & Battery:** Open-Meteo weather (tap to refresh) + vector battery level & charging indicator.
- **System Vitals:** Real-time `CPU`, `Memory`, and `Disk C:` usage tiles.
- **Collapsible Notes & Timer (60 FPS):** Smoothly expands/collapses; both Notes and `HR : MIN : SEC` numeric Timer save automatically when you click outside or press `Enter`.
- **System Tray Menu:** Toggle visibility, Start on Windows Boot, or reset position.

## Build Locally
Requires Windows 10/11 (uses the built-in .NET Framework 4.x `csc.exe` compiler):

```powershell
.\build.ps1
```

Output: `dist\LiteDash.exe`

