<p align="center"><img src="src/Assets/logo.png" width="96" alt="Lumis logo"></p>

<h1 align="center">Lumis</h1>
<p align="center"><b>FSR 4 upscaling and real HDR for your PC games – in one click, fully reversible.</b><br>
Unofficial community tool · Windows 10 / 11 · 19 languages</p>

---

## What it does

**Upscaling tab** – finds your installed games (Steam, Epic, GOG, Ubisoft, Xbox / Microsoft Store and more) and installs [OptiScaler](https://github.com/optiscaler/OptiScaler) with one click.
- **RDNA 4** (RX 9000): native FSR 4.
- **RDNA 3 / RDNA 2** (RX 7000 / 6000): FSR 4 through AMD's INT8 model (RDNA 3 needs AMD Software 26.6.2 or newer).
- **Every other GPU** (NVIDIA, Intel, older AMD): FSR 3.1 or XeSS, plus an experimental INT8 switch.
- Optional FSR frame generation in DirectX 12 games, update all games with one button, and a clear status per game (installed, update available, already installed by another tool, game already has FSR 4, …).
- **A game is missing?** Click **Add game** and pick the game's .exe – or simply a shortcut from your desktop or games folder (Steam, Epic and Xbox app shortcuts work too). You can also drag the shortcut onto the Lumis window.
- Old Microsoft Store versions (UWP apps from before the Xbox app) are shown but blocked: Windows locks their folder and encrypts the game file, so no tool can add anything there.

**HDR tab** – installs [RenoDX](https://github.com/clshortfuse/renodx) HDR mods together with ReShade (add-on version).
- Reads the official RenoDX mod list and matches it to your games.
- Downloads the mod straight from its author's page; mods that are only on Nexus Mods are installed from the file you downloaded.
- Writes your display's brightness (peak / game / menu nits) into the mod as starting values.
- Works together with OptiScaler in the same game (ReShade is then loaded by OptiScaler).
- Shows whether a game already has native HDR (data from [PCGamingWiki](https://www.pcgamingwiki.com)), so you know when a mod is not needed.
- Warns honestly before installing when a mod is known not to work on your PC (for example the Resident Evil 2 / 3 / 7 mod on AMD cards).
- Checks after you played: the game card shows whether HDR was really active at the last start, or whether the mod was not loaded.
- Applies known game fixes automatically (for example Black Myth: Wukong's built-in web browser, which crashes the game together with ReShade) and undoes them on **Remove**.

**Safety**
- Every replaced file is backed up; **Remove** restores the game folder exactly as it was.
- Detects mods that are already in a game (OptiScaler, RenoDX, ReShade, Special K, DXVK, ENB, REFramework, ASI loaders, Script Hook, BepInEx, MelonLoader, UE4SS, …) and shows them on the game card.
- Games with anti-cheat and known online games are **blocked** to protect your account.
- Downloads come only from the official sources, are checked against GitHub's checksum where available, and are scanned with Microsoft Defender.
- No telemetry. Only the game name is sent to the Steam store search (cover pictures) and to PCGamingWiki (native HDR info); both can be turned off.

**Updates**
- Lumis updates itself automatically, like Discord: on start it checks the project's GitHub releases, downloads the new version, verifies it against GitHub's SHA-256 checksum and Microsoft Defender, swaps it in and restarts within seconds.
- If a new version comes out while Lumis is open, it is installed quietly in the background and starts with the next launch (or at once with the **Restart to update** button).
- For maintainers: attach the new `Lumis.exe` to a GitHub release tagged `v1.2.3`. Write `[required]` in the release notes to make Lumis restart into it immediately, even while it is open.

## Download and start

1. Download `Lumis.exe` from the [latest release](https://github.com/LaViewer/Lumis/releases/latest).
2. Start it. No installation needed; it uses the .NET Framework 4.8 that is part of Windows 10 and 11.
   Lumis is not code-signed yet, so Windows SmartScreen may warn you the first time: click **More info → Run anyway**.
3. Optional portable mode: put an empty file named `portable.txt` next to `Lumis.exe`, and all data stays in a `Lumis-Data` folder beside it.

In the game: **Insert** opens the OptiScaler menu, **Home** opens the ReShade / RenoDX menu.

## Languages

English, Deutsch, Français, Español, Italiano, Português (Brasil), Nederlands, Polski, Čeština, Svenska, Türkçe, Русский, Українська, العربية, हिन्दी, 日本語, 한국어, 简体中文, 繁體中文.
Translations live in `src/Lang/*.json`. Corrections are very welcome.

## Build from source

Requirements: the .NET SDK (8 or newer) on Windows.

```
cd src
dotnet build -c Release
```

The result is `src/bin/Release/net48/Lumis.exe`.

## Disclaimer

Lumis is an **unofficial** community tool. It is not made, endorsed or supported by AMD, NVIDIA, Intel, Microsoft, the OptiScaler team, ReShade or RenoDX. FSR and Radeon are trademarks of Advanced Micro Devices, Inc.
Mods change game files. Use them at your own risk, and never in online games or games with anti-cheat.

## Credits

Lumis only automates the work of these projects – all credit goes to their authors:
OptiScaler · AMD FidelityFX SDK · RenoDX and every RenoDX mod author · ReShade (crosire) · fakenvapi · Intel XeSS · 7-Zip.
See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for licenses and sources.

## License

Lumis is released under the [MIT License](LICENSE). Downloaded components keep their own licenses.
