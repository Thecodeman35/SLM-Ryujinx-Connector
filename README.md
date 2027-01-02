# SLM Connector

An independent Windows desktop companion for Switch Library Manager Web (SLMW) and Ryujinx.

SLM Connector is a community project and is not affiliated with either application.

## Features

- Browse and search your SLMW catalog.
- View game artwork, information, and metadata.
- Download games, updates, and DLC from your configured SLMW server.
- Automatically convert NSZ/XCZ files to NSP/XCI.
- Drag catalog entries into your local library to initiate downloads.
- Scan and manage your local game library.
- Launch games directly in Ryujinx.
- Copy game information and metadata to the clipboard.
- Receive SLM console transfers and update console inventory.

## Requirements

- Windows x64
- .NET 10 SDK for building
- Internet access during the build
- An SLMW server and read-only API key
- An optional SLM console key for receiving transfers and reporting inventory
- Ryujinx and your own required firmware and keys

## Build

From PowerShell in the project directory.

```powershell
Clear-Host
.\build.ps1
```

To build and launch.

```powershell
Clear-Host
.\build.ps1 -Launch
```

The build creates a self-contained application in `publish-python` and installs the Python and NSZ dependencies required for conversion.

## Setup

1. Enter your SLMW server address and read-only API key.
2. Select **Load catalog**.
3. Click **Game folder** to select your local library folder.
4. Click **Ryujinx executable** to select your emulator.
5. Search for a game and choose the content to download.

Select **Download game** or drag a catalog entry into **Local games**.

Select a local game and choose **Play game** to launch it in Ryujinx.

## Local Library

- Scan your game folder to refresh the local library.
- Right-click a game to access playback and deletion options.
- Review related updates and DLC before deleting files.
- Right-click the information or metadata pane to copy its contents.

## SLM Console Integration

A console key is optional for direct downloads.

- **Receive from SLM** accepts transfers initiated through SLMW.
- **Update SLM inventory** reports your reviewed local inventory to your configured SLM console.

## Privacy and Safety

- Downloads come from your configured SLMW server.
- Saved credentials use Windows Credential Manager.
- Preferences are stored locally under Windows LocalAppData.
- Conversion uses your locally supplied keys.
- HTTPS is recommended when available.
- Deleting files on network shares may be permanent.

This repository contains no games, firmware, console keys, credentials, or emulator binaries.

## Planned Features

- Nintendo Switch 2 NUP support
- Additional emulator integration for Switch 2 content

## Project Status

This project is under active development. Feedback, bug reports, and suggestions are welcome through GitHub Issues and Discussions.

## License

All rights reserved. No open-source license has been selected.
