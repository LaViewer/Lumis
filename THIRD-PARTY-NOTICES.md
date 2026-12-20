# Third-party notices

Lumis itself contains **no third-party binaries**. Every component below is downloaded at run time, on the user's request, from its official source. Each component keeps its own license; the license files that come with a component are copied into the game folder together with it (for example `OptiScaler-Licenses\`).

| Component | Used for | License | Official source |
|---|---|---|---|
| OptiScaler | Replaces a game's upscaler with FSR 4 / FSR 3.1 / XeSS | GPL-3.0 | https://github.com/optiscaler/OptiScaler |
| AMD FidelityFX SDK (FSR) | FSR upscaling and frame generation, shipped inside the OptiScaler release | MIT / AMD license terms | https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK |
| Intel XeSS | Shipped inside the OptiScaler release | Intel Simplified Software License | https://github.com/intel/xess |
| fakenvapi | NVIDIA API stand-in for AMD and Intel GPUs, shipped inside the OptiScaler release | MIT | https://github.com/FakeMichau/fakenvapi |
| RenoDX | HDR engine; each game mod is made by the author shown in the app | MIT | https://github.com/clshortfuse/renodx |
| RenoDX mod list | List of available HDR mods (read at run time) | MIT | https://github.com/clshortfuse/renodx/wiki/Mods |
| ReShade (add-on version) | Loads RenoDX into the game | BSD-3-Clause | https://reshade.me |
| 7-Zip (7zr.exe) | Unpacks downloads only on Windows versions whose built-in `tar` cannot read 7z | LGPL-2.1 | https://www.7-zip.org |
| PCGamingWiki | Shows whether a game has native HDR (read at run time, nothing redistributed) | CC BY-NC-SA 3.0 | https://www.pcgamingwiki.com |
| Steam store artwork | Optional cover pictures | © Valve and the respective publishers; shown, never redistributed | https://store.steampowered.com |

## Trademarks

AMD, Radeon and FidelityFX are trademarks of Advanced Micro Devices, Inc. NVIDIA and DLSS are trademarks of NVIDIA Corporation. Intel and XeSS are trademarks of Intel Corporation. Windows and Xbox are trademarks of Microsoft Corporation. Steam is a trademark of Valve Corporation. All other names belong to their owners. Lumis is not affiliated with, endorsed or supported by any of them.
