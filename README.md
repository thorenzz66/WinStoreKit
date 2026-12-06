# WinStoreKit

**Download once. Install anywhere. Keep your applications offline.**

WinStoreKit is a Microsoft Store offline package builder for Windows. It downloads applications, automatically collects their required dependencies, and turns them into reusable installation packages that you can store, transfer and deploy whenever you need them.

Unlike tools focused primarily on installing and updating applications, WinStoreKit focuses on building your own offline software library.

Download your applications once. Keep them on a USB drive, external disk or deployment archive. Reinstall them whenever you need them — even when an internet connection or Microsoft Store access isn't available.

**Current releases:**
- **V1.1.0** – PowerShell offline package builder.
- **V2.0.2 Alpha** – WPF desktop application with a functional Download Center and Settings, including system-wide Microsoft Store automatic-update control.

---

## What Makes WinStoreKit Different?

WinStoreKit is designed around one central idea: **an application download should become a reusable offline installation package, not just another installation.**

A typical package-management workflow focuses on finding and installing software.

WinStoreKit goes further by preparing complete installation folders containing the application packages, required dependencies and generated installation scripts.

This makes it particularly useful for:

- Building a personal offline software collection.
- Preparing USB drives containing your essential Windows applications.
- Reinstalling applications after a clean Windows installation.
- Deploying the same applications across multiple computers.
- Preparing software collections for environments with limited or no internet access.
- Creating reusable application deployment packages.

## How It Works

The WinStoreKit V1 workflow:

1. **Search** – Find Microsoft Store applications using available catalogue search sources.
2. **Queue** – Add applications to your download queue. Search for more applications and add them without restarting the process.
3. **Download** – Download the selected applications and automatically resolve their required dependencies.
4. **Prepare** – WinStoreKit organizes the application packages and dependencies into an offline installation folder.
5. **Install** – Use the generated installation scripts to install one application or an entire collection.

### Generated Offline Installation Packages

For an individual application, WinStoreKit generates an installation folder containing the application packages, dependencies and installation scripts.

The generated scripts include:

| Script | Purpose |
|---|---|
| `install.bat` | Standard installation |
| `install-silent.bat` | Silent installation |
| `install-all-users.bat` | All-users installation |

During installation, WinStoreKit's generated scripts check whether required dependencies are already installed. Existing dependencies can be skipped, while missing dependencies are installed from the downloaded offline package.

You don't need to download the same dependencies repeatedly or manually assemble the installation process.

### Batch Offline Package Creation

You can also queue multiple applications and generate one combined offline installation package.

Instead of creating separate installation workflows for every application, WinStoreKit prepares a single output folder containing the selected applications, their dependencies and shared installation scripts.

The result is a portable software collection that can be installed using a single script.

For example, you could prepare a USB drive containing your browser, media player, utilities and other essential applications, ready for your next Windows installation.

### Microsoft Store Integration

Compatible Microsoft Store packages retain their Store identity when installed.

This allows supported applications to appear as installed in Microsoft Store and receive updates through the normal Store update mechanism, subject to package compatibility and publisher availability.

---

## WinStoreKit vs. Traditional Package Managers

WinStoreKit and tools such as UniGetUI serve related but different purposes.

| Capability | WinStoreKit | Traditional package-management workflow |
|---|---|---|
| Discover applications | Yes | Yes |
| Install applications | Yes | Yes |
| Download applications for offline storage | Core functionality | Depends on package manager |
| Automatically collect dependencies for offline deployment | Core functionality | Depends on package manager |
| Generate reusable offline installation folders | Yes | Not generally the primary focus |
| Generate installation scripts | Yes | Depends on package manager |
| Queue multiple applications for one offline package | Yes | Depends on package manager |
| Reuse downloaded packages without downloading again | Yes | Depends on package manager |

**The key difference is the end result.**

WinStoreKit is not simply about getting software installed. It is about creating and maintaining a reusable collection of offline-ready applications that you control.

---

## Features

### WinStoreKit V1.1 – Offline Package Builder

The original PowerShell implementation provides:

- Microsoft Store application discovery using available search sources.
- Microsoft Store product ID lookup.
- Three-state eligibility verification: Free, Paid and Unverified.
- Protection against downloading paid or unverified applications.
- Support for free applications with in-app purchases.
- Multiple application selection and download queues.
- Automatic dependency resolution and downloading.
- Download progress and speed reporting.
- Reusable offline installation folders.
- Generated standard, silent and all-users installation scripts.
- Combined batch installation packages.
- Package manifests documenting downloaded files.

**V1.1.0 release:** [View GitHub release tag](https://github.com/Thorenzz66/WinStoreKit/releases/tag/v1.1.0)

### WinStoreKit V2 – Modern Desktop Application

V2 is the next generation of WinStoreKit, built as a modern Windows desktop application using WPF and .NET 10.

#### Functional Features

- **Download Center**
  - Microsoft Store application search.
  - Download queue and progress tracking.
  - Application packages and automatic dependency collection.
  - Offline Collection Builder for reusable offline installation packages.
  - Generated installation scripts for current-user, all-users provisioning where supported, and silent installation.

- **Settings**
  - Dedicated settings page with a system-wide Microsoft Store automatic-update control.
  - Option to disable automatic updates for Microsoft Store applications across the system.
  - Option to restore the Store update policy that was in place before WinStoreKit changed it.
  - Backup and preservation of the existing registry/policy state before making a change.
  - Protection checks to help avoid overwriting settings that have been changed externally.
  - Administrator elevation through UAC when Windows requires elevated permissions.

#### System-wide Store Update Control

The Store Update Control feature gives the user control over automatic updates for Microsoft Store apps without having to change the setting manually in Windows policy or the registry.

When automatic updates are disabled, WinStoreKit preserves the previous Store update policy so it can be restored later. Before restoring, the app checks for externally changed settings to help protect changes made outside WinStoreKit. Operations that require administrative permissions request elevation through Windows UAC.

**Scope and safety:** this control applies only to automatic updates for Microsoft Store applications. It does not disable Windows Update, Windows security updates, or other Windows servicing mechanisms.

#### Development Status

**Current version: WinStoreKit V2.0.2 Alpha**

The Download Center and Settings are functional. Discover, Categories, My Library and Updates are currently UI placeholders and remain under development.

V2 is actively evolving and is not yet a complete replacement for the V1.1 workflow.

---

## Screenshots

### Download Center — V2.0.2

| Light mode | Dark mode |
|---|---|
| ![Download Center Light](docs/screenshots/downloads-2.0.2-light.png) | ![Download Center Dark](docs/screenshots/downloads-2.0.2-dark.png) |

### Settings — V2.0.2

| Light mode | Dark mode |
|---|---|
| ![Settings Light](docs/screenshots/settings-light.png) | ![Settings Dark](docs/screenshots/settings-dark.png) |

### Discover — Earlier UI Preview

| Light mode | Dark mode |
|---|---|
| ![Discover Light](docs/screenshots/discover-light.png) | ![Discover Dark](docs/screenshots/discover-dark.png) |

### Earlier Downloads UI

| Light mode | Dark mode |
|---|---|
| ![Earlier Downloads Light](docs/screenshots/downloads-light.png) | ![Earlier Downloads Dark](docs/screenshots/downloads-dark.png) |

---

## Downloads

Official release packages and versioned source code are available through GitHub.

- [WinStoreKit V1.1.0](https://github.com/Thorenzz66/WinStoreKit/releases/tag/v1.1.0)
- [GitHub Releases](https://github.com/Thorenzz66/WinStoreKit/releases)
- [Source Repository](https://github.com/Thorenzz66/WinStoreKit)

### V2.0.2 Alpha — Windows x64 Packages

The V2.0.2 Alpha release is available in two Windows x64 configurations:

| Package | Description |
|---|---|
| [Framework-dependent ZIP](https://github.com/Thorenzz66/WinStoreKit/releases/download/v2.0.2-alpha/WinStoreKit-2.0.2-alpha-win-x64-framework-dependent.zip) | Smaller package; requires the .NET 10 Windows Desktop Runtime (x64). |
| [Self-contained ZIP](https://github.com/Thorenzz66/WinStoreKit/releases/download/v2.0.2-alpha/WinStoreKit-2.0.2-alpha-win-x64-self-contained.zip) | Includes the required .NET runtime; does not require a separate .NET Desktop Runtime installation. |

Both packages contain the same WinStoreKit application. Choose the framework-dependent package if the required runtime is already installed, or the self-contained package for a more portable setup. See the [V2.0.2 Alpha release page](https://github.com/Thorenzz66/WinStoreKit/releases/tag/v2.0.2-alpha) for release information.

---

## Requirements

### WinStoreKit V1

- Windows.
- Windows PowerShell.
- Internet connection for application discovery and downloading.
- Winget for the Winget search option.

### WinStoreKit V2

- Windows 10 or Windows 11 (64-bit).
- .NET 10 Windows Desktop Runtime (x64) for framework-dependent builds.
- Internet connection for online Store discovery and downloads.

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

Planned improvements include:

- Continued refinement of the V2 desktop application.
- Expanded application discovery and search.
- Improved download reliability and error handling.
- Enhanced batch download and offline package workflows.
- A generated deployment script for integrating prepared application packages directly into Windows installation media.

### Planned: Windows Installation Media Integration

One of the longer-term goals is to allow users to take their prepared WinStoreKit offline application collection and generate a deployment script for integration into a Windows installation USB or ISO workflow.

The objective is to have selected applications installed automatically during the initial Windows setup process, reducing the amount of manual configuration after installation.

This feature is planned and is not yet available.

---

## Important Information

WinStoreKit is an independent community project and is not affiliated with, endorsed by, or officially supported by Microsoft.

V1 uses Microsoft Store catalogue services and third-party services to resolve package download links. Availability and compatibility of external services may change.

Application availability, licensing, regional restrictions and installation requirements remain subject to Microsoft and the original application publishers. Package availability through WinStoreKit does not grant additional application licences or usage rights.

Always ensure that you have the appropriate rights and licences for the applications you download and deploy.

---

## Project Status

**V1.1.0 – Released**

The PowerShell offline package builder is available with three-state application eligibility verification.

**V2.0.2 Alpha – In Development**

The next-generation WPF desktop application is actively being developed. Features and interfaces may change as development progresses.

Feedback, bug reports and suggestions are welcome.

---

## Author

**Thorenzz**

Created and developed independently.

*Built with a focus on offline software preservation, reusable application deployment and practical Windows administration.*
