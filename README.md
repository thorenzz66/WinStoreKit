# WinStoreKit

**A Microsoft Store package discovery and offline deployment toolkit for Windows.**

WinStoreKit is a Windows application project designed to make discovering, downloading and preparing Microsoft Store applications for offline installation easier.

It combines a modern Windows desktop experience with practical offline deployment capabilities, allowing users to build reusable installation packages containing applications and their required dependencies.

**Current development release: V2.0.1 Alpha**

---

## Overview

WinStoreKit has evolved from a PowerShell-based offline package builder into a modern Windows desktop application.

The project currently contains two generations:

- **WinStoreKit V1:** The original PowerShell-based offline Store package builder.
- **WinStoreKit V2:** The new WPF desktop application, featuring a redesigned interface and an expanded application management workflow.

V2 is the primary development direction, while V1 remains preserved as part of the project's history and functionality.

## Screenshots

### Discover

| Light mode | Dark mode |
|---|---|
| ![Discover Light](docs/screenshots/discover-light.png) | ![Discover Dark](docs/screenshots/discover-dark.png) |

### Downloads

| Light mode | Dark mode |
|---|---|
| ![Downloads Light](docs/screenshots/downloads-light.png) | ![Downloads Dark](docs/screenshots/downloads-dark.png) |


## Features

### WinStoreKit V2

The new desktop application includes:

- **Application discovery** – Explore and search for Microsoft Store applications.
- **Download Center** – Manage application downloads through a dedicated interface.
- **Automatic dependency collection** – Identify and collect required application dependencies.
- **Framework package handling** – Include relevant framework packages alongside applications.
- **Batch downloads** – Download multiple applications in a single workflow.
- **Offline package preparation** – Prepare application packages and dependencies together for offline deployment.
- **Modern Windows interface** – A Windows 11-inspired desktop experience with light and dark themes.

### WinStoreKit V1 – Legacy Offline Builder

The original PowerShell implementation provides:

- Microsoft Store application searches using Winget and Store REST APIs.
- Support for Microsoft Store product IDs.
- Free-app eligibility checks using Microsoft Store pricing information.
- Multiple application selection.
- Package download queues with retry handling.
- Download progress and speed reporting.
- Reusable offline installation folders.
- Generated installation scripts for visible or silent current-user installation.
- Package manifests documenting downloaded files.

V1 supports free applications, including free applications that offer in-app purchases. Paid applications are excluded by its eligibility checks.

---

## Downloads

Official release builds will be published through the repository's **GitHub Releases** section.

V2 release packages are planned in two configurations:

| Package | Description |
|---|---|
| Standalone | Self-contained Windows x64 application. Includes the required .NET runtime. |
| Framework-dependent | Smaller Windows x64 package requiring the .NET 10 Desktop Runtime. |

The standalone package is recommended for users who do not already have the required runtime installed.

---

## Requirements

**WinStoreKit V2**

- Windows 10 or Windows 11 (64-bit).
- For the framework-dependent build: .NET 10 Windows Desktop Runtime (x64).
- Internet connection for online Store discovery and downloads.

**WinStoreKit V1**

- Windows.
- Windows PowerShell.
- Winget for the Winget search option.
- Internet connection.

---

## Building from Source

WinStoreKit V2 uses:

- C#
- .NET 10
- Windows Presentation Foundation (WPF)

Clone the repository:

```powershell
git clone https://github.com/Thorenzz66/WinStoreKit.git
cd WinStoreKit
```

Build the application:

```powershell
dotnet build .\WinStoreKit.App\WinStoreKit.App.csproj -c Release
```

Publish a standalone Windows x64 build:

```powershell
dotnet publish .\WinStoreKit.App\WinStoreKit.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\artifacts\WinStoreKit-Standalone
```

Publish a framework-dependent Windows x64 build:

```powershell
dotnet publish .\WinStoreKit.App\WinStoreKit.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\artifacts\WinStoreKit-Framework
```

---

## Development Roadmap

Planned areas of continued development include:

- Further refinement of the desktop interface.
- Improved download reliability and error handling.
- Enhanced download progress and management.
- Expanded application discovery and search.
- Further refinement of installation workflows.
- Additional usability improvements.

Roadmap items represent development intentions and are not guaranteed release features.

---

## Important Information

WinStoreKit is an independent community project and is not affiliated with, endorsed by, or officially supported by Microsoft.

V1 uses Microsoft Store catalogue services and a third-party service to resolve package download links. Availability and compatibility of external services may change.

Application availability, licensing, regional restrictions and installation requirements remain subject to the original publishers and Microsoft Store.

Always ensure that you have the appropriate rights and licences for the applications you download and deploy.

---

## Project Status

**V2.0.1 Alpha**

WinStoreKit V2 is actively under development. Features and interfaces may change as the project evolves.

Feedback, bug reports and suggestions are welcome.

---

## Author

**Thorenzz**

Created and developed independently.

*Built with a focus on practical Windows application management, offline deployment and usability.*