# SLM Connector

SLM Connector is an independent Windows companion for Switch Library Manager Web (SLMW). Browse your server's catalog, download your authorized game backups into local game folders, and launch them with your configured emulators.

**Current release: Build 63 (v63.0) — development preview**

## What's new since v50.0

- Switch 2 and Switch 1 integration: independent game folders and emulator executables, automatic platform-based download routing, and a single combined local library and SLM catalog.
- Experimental NUP and NX support: native downloads, local scanning and direct emulator launch. The connector selects the highest-version eligible local NUP/NX automatically rather than prompting for a file.
- Independent Switch 2 and Switch 1 filters, shared title/title-ID search, and live counts for both libraries. Platform filters and download preferences persist between sessions.
- A cleaner resizable three-panel workspace with aligned section headings, consistent rounded controls, light/dark themes, and a percentage transfer progress indicator.
- Game artwork, automatically scrolling screenshots, responsive information cards, descriptions, supported language/genre tags, raw metadata and copy options. A title-page fallback retrieves metadata when it is missing from the catalog.
- Download options for base game, latest update, DLC or all available files; platform-aware conversion of NSZ/XCZ to NSP/XCI; duplicate-response detection and existing-file checks.
- Local Play game and reviewed Delete actions, and a combined PC inventory report for both platforms using one dedicated console key.
- Source-integrity verification and focused automated rule checks for platform routing, version selection, combined inventory, and metadata parsing.

## Requirements

- Windows x64 and the .NET 10 SDK to build.
- Internet access for .NET and the private Python/NSZ build dependencies.
- Your SLMW address and read-only API key. Console transfer and inventory features also require a dedicated PC console key.
- Your own emulator installations, authorized backups, firmware and keys, as required by your setup.

No games, firmware, keys, credentials or emulator binaries are included. The connector is independent of SLMW and the emulators.

## Build or upgrade

Download the source release or clone this repository. Extract the complete release into your permanent SLM Connector folder. Close the application before overwriting a previous version. From PowerShell in that folder:

```powershell
Clear-Host
.\build.ps1 -Launch
```

The script verifies the source hashes, publishes the self-contained Windows application to `publish-python`, and provisions a private Python runtime and NSZ converter. The executable is `publish-python\SLM Connector.exe`. Keep its `tools` folder beside the executable. The folder and executable names remain stable across releases.

To run the focused rule checks:

```powershell
Clear-Host
dotnet run --project .\tests\ConnectorRules.Tests.csproj
```

## Connect and configure

1. Enter your SLMW server URL and read-only API key under **SLM Connection**, then select **Load catalog**.
2. Under **Switch 2** and **Switch 1**, configure the separate game folders and corresponding emulator executables. Click a path field to browse or type its path.
3. Enable either or both platform filters. The search box searches both local games and catalog titles by name or title ID. Each heading counts the games currently displayed.
4. Select a catalog game to inspect its artwork, description, available update and DLC, and other metadata.

The two full-height dividers resize the three joined content panes. The dark mode toggle is at the bottom right. Game descriptions and screenshots scroll automatically; mouse or keyboard navigation remains available. Platform and search filters affect the display only, not the full local inventory.

## Download and play

Select a catalog game, choose the desired download content, then click **Download** or drag the game into **Local games**:

| Option | Requested contents |
| --- | --- |
| Base game | Base game only |
| Game + latest update | Base and latest available update |
| Game + DLC | Base and available DLC |
| All files | Base, latest available update and available DLC |

The connector uses SLMW platform metadata or known title ID namespaces to route the complete download to the configured game folder for that platform. Unknown platforms are blocked rather than sent to the wrong folder. NSZ and XCZ are converted to NSP and XCI; NUP and NX are kept in their original format. The progress bar shows per-file percentage when the transfer length is known, or Working otherwise. Existing matching files and repeated download responses are skipped; mismatches are not silently overwritten.

Select a local game and choose **Play game**. The connector passes the chosen local file to the configured emulator without an intermediate file-picker prompt. Select **Delete** to review related local files before removal. Update and DLC files are unchecked by default in the deletion review. Network-share deletion may be permanent.

## Switch 2 / NUP and NX integration

NUP/NX support is experimental. The configured game folder identifies the local platform; an extension alone does not determine the platform. A bracketed NUP/NX title ID ending in `800` is treated as a possible standalone launch candidate for the matching base title ID. Files without a bracketed ID can appear as local-only entries.

- Play game selects the eligible package with the highest bracketed numeric version (for example, `[v458752]`).
- If versions are equal or unknown, the base package is preferred.
- If only a base or eligible standalone NUP/NX is available, it is selected automatically.
- Conventional standalone NSP/XCI updates and DLC are not passed to the emulator as launch targets.

The selected emulator determines whether a particular NUP/NX is bootable and whether separately stored updates must be applied through its own update-management workflow. The connector does not merge, install or apply separate updates inside an emulator. Selecting the highest NUP/NX version is not a guarantee that the selected file can run independently.

SLMW may classify a playable standalone NUP as an update with a missing base game. If SLMW omits a title from its catalog or download API, the connector cannot obtain it through the catalog. A locally available copy can still be scanned and offered for launch. Report SLMW classification issues to its maintainer.

## Game information and metadata

The inspector displays game artwork, screenshots, responsive rounded fact cards, and descriptions in both light and dark themes. Original metadata remains accessible through **All metadata**, **Copy info** and **Copy metadata**.

The connector reads the configured SLMW catalog and library export, then tries the existing `/title/{titleId}.html` page if descriptions or screenshots are missing. Access depends on the SLMW version and the read-only key's permissions. Relative images resolve against your server; external HTTPS images never receive your SLMW API key. If page access fails or metadata is unavailable, the connector reports the reason instead of inventing information. Reload the catalog to retry.

## PC console registration, transfers and inventory

Use a dedicated PC console key, not a key belonging to a physical console.

- **Receive** allows SLMW console pushes to the desktop connector. Known platforms route automatically; an explicit destination is offered only for unrecognized requests.
- **Scan games** (under either platform) opens one combined PC inventory review. Both folders are scanned and reported with separate counts in a single full inventory payload.
- SLMW replaces the inventory associated with the PC console key. Incomplete, overlapping or unrecognized inventory entries block reporting. The connector does not need a separate Switch 2 console key.

Server-side support for mixed-platform inventory, SLMW API behavior, and emulator compatibility depend on the installed versions and should be verified in your environment.

## Privacy and safety

Preferences are stored under the current user's LocalAppData. Optional saved credentials use Windows Credential Manager. Use HTTPS when available. Review inventory submissions and deletion selections before confirming. NSZ conversion can use your local `prod.keys`; never publish keys, credentials, local settings, or game files.

This project is a development preview. Third-party runtime components retain their respective licenses. No project license has been selected.
