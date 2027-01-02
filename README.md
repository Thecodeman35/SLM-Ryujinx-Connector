# SLM Connector

An independent Windows companion for Switch Library Manager Web (SLMW) and Ryujinx. This project is not an official release of either application. NUP support to be added soon.

## Features

- Browse a configured SLMW catalog, search by name or title ID, and view game information and artwork.
- Download selected content from the user's configured SLMW server. Choose the base game, latest update, DLC, or all available files as appropriate.
- Convert NSZ/XCZ files to NSP/XCI using a local NSZ runtime.
- Scan the local game folder, launch a base game with the configured Ryujinx executable, and review files for deletion.
- Optionally receive SLM console transfers and review the local inventory before updating the console's reported inventory.

## Requirements

- Windows x64 and the .NET 10 SDK for building.
- Internet access for NuGet and Python/NSZ dependencies during the build.
- An accessible SLMW instance and a read-only API key for catalog browsing and downloads.
- A separate SLM console key for console receiving and inventory reporting.
- Ryujinx and user-provided firmware and keys as required for the user's setup.

Downloads come from the user's configured SLMW instance. This repository contains no games, console keys, firmware, server credentials, or emulator binaries.

## Build

From PowerShell in the project directory

```powershell
Clear-Host
.\build.ps1
```

To build and launch

```powershell
Clear-Host
.\build.ps1 -Launch
```

The build publishes a self-contained Windows x64 application to `publish-python` and provisions a private Python 3.11 runtime with NSZ 5.0.0 under its `tools` directory. Keep that directory beside the executable. The source manifest verifies the included C# and project files before publishing.

## Connect

1. Enter your own SLMW server address and read-only API key, then select **Load catalog**.
2. Click the **Game folder** field to select a folder and the **Ryujinx executable** field to select the executable. You can also type paths directly or press Enter in either field to browse.
3. Search the catalog and select a game. Choose the content option and select **Download game**, or drag the catalog entry to **Local games**.
4. Select a local game and choose **Play game** to launch it in Ryujinx. Manage updates and DLC in Ryujinx separately.

The SLM console key is optional for direct downloads. Use **Receive from SLM** for a console push. **Scan local games** opens a review panel; **Update SLM inventory** replaces the reported inventory for the configured console after confirmation.

## Privacy and safety

Use your own authorized backups and keys. The connector stores preferences under the current Windows user's LocalAppData and can store opted-in API and console credentials in Windows Credential Manager. Use HTTPS where available; HTTP exposes credentials to the network. Review inventory changes and delete selections carefully. Network-share deletion may be permanent.

NSZ conversion looks for the user's local `prod.keys` in supported Ryujinx and Switch locations. Never commit keys, credentials, game files, or local settings.

## Project status

This is a development preview. SLMW page-derived information can depend on the server version and permissions. Test against your own SLMW installation. Third-party runtime components are downloaded during the build and retain their respective licenses.

No project license has been selected yet. Choose and add a license before inviting reuse or contributions.
