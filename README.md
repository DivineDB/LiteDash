<p align="center">
  <img src="assets/logo.jpg" alt="LiteDash Logo" width="96" />
</p>

<h1 align="center">LiteDash</h1>

<p align="center">
  <img src="assets/preview-warm.jpg" alt="LiteDash" width="100%" />
</p>

<p align="center">
  <img src="assets/preview-dark.jpg" alt="LiteDash" width="100%" />
</p>

<p align="center">
  <img src="assets/preview-red.jpg" alt="LiteDash" width="100%" />
</p>

A lightweight, wallpaper-adaptive desktop sidebar widget for Windows 10/11 — built as a single standalone `.exe` (**98 KB**) with zero external runtime dependencies.

## Features

- **Wallpaper-Adaptive Smoked Glass:** Automatically samples your current Windows wallpaper every 5 seconds and adapts the panel tint and accent color with guaranteed text contrast.
- **Desktop-Pinned & Draggable:** Sits cleanly on your desktop without appearing in the taskbar, remembers your position, and scales cleanly at any DPI.
- **Clock, Date & Editable Greeting:** Clean `SF Pro Display` / `Segoe UI` typography. Click the greeting (`Good evening, <Name>`) to customize your name inline.
- **Live Weather (City or Pincode):** Powered by Open-Meteo and OpenStreetMap Nominatim.
  - Click the **subline** (`Gwalior · Feels 17° · Wind 3 km/h`) to enter any **city name** or **pincode / postal code**.
  - Click the **temperature / condition** (`17°C Clear Sky`) to refresh anytime.
- **Battery & Charging Indicator:** Vector battery icon with live fill percentage and charging bolt when plugged in.
- **System Vitals:** Real-time `CPU`, `Memory`, and `Disk C:` usage tiles.
- **Smooth Collapsible Notes & Timer:**
  - **Notes:** Click `NOTES` to expand/collapse. Click inside the card to write — saves automatically when you click outside or press `Enter`.
  - **Timer (`HR : MIN : SEC`):** Click `TIMER` to expand/collapse. Click `HR`, `MIN`, or `SEC` to type digits (automatically zero-pads single digits like `5` → `05` on blur/`Enter`), with `Start / Pause`, `+1m`, `Reset`, and sound alert on completion.
- **System Tray Menu:** Right-click the tray icon to **Show / Hide**, toggle **Start with Windows**, **Reset Position**, or **Exit**.

## Download

Grab the latest `LiteDash.exe` from [GitHub Releases](https://github.com/DivineDB/LiteDash/releases) and run it — no installer or extra runtime required.

- **Wallpaper Pack:** [Download all wallpapers (`walls.zip`)](https://github.com/DivineDB/LiteDash/releases/download/v1.6.5/walls.zip)

Settings are saved automatically to `%AppData%\LiteDash\settings.json`.

## Build Locally

Requires Windows 10/11 (uses the built-in .NET Framework 4.x `csc.exe` compiler):

```powershell
.\build.ps1
```

Output: `dist\LiteDash.exe`
