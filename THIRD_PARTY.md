# Third-party notices

## Windows Memory Cleaner 3.0.8

- Upstream author: Igor Mundstein and contributors.
- Repository: https://github.com/IgorMundstein/WinMemoryCleaner
- Commit: [e10f6ddf4d90f9ff85a04162d0c9429bc1dcab57](https://github.com/IgorMundstein/WinMemoryCleaner/tree/e10f6ddf4d90f9ff85a04162d0c9429bc1dcab57/src)
- License: [GNU General Public License v3.0](third_party/WinMemoryCleaner/LICENSE).
- Local directory: `third_party/WinMemoryCleaner/`.

Changes made on 2026-12-25 for DeskPilot:

- Adapted system memory methods from `Service/ComputerService.cs` into `Reclaimer.cs`. Replaced the original UI, logging, configuration and invocation with a validated bit mask and process exit status. Process working sets are handled separately in DeskPilot.
- Kept the Windows definitions from `Core/Constants.cs`, removing application-specific constants. Included `Core/Structs.cs`, `Interop/NativeMethods.cs` and `Model/OperatingSystem.cs` for Windows interop and version checks.
- DeskPilot builds these sources directly. No upstream executable is required. See the included license for warranty and redistribution terms.

The game launchers, MCP hosts and third-party uninstallers are not distributed with DeskPilot. Their names identify compatibility only. No Geek Uninstaller, Playnite or BCUninstaller code is included.
