# WinStoreKit v1.0
**Direct Microsoft Store Offline Package Builder & Global App Fetcher**  
*Made by Thorenzz*

**WinStoreKit v1.0** is a standalone, portable Windows 10/11 utility that searches Microsoft Store catalogs worldwide and downloads official `.msix`, `.appx`, `.msixbundle`, and `.appxbundle` packages—along with all required runtime dependencies—directly from Microsoft's CDN.

---

## Key Features

* **Global Geo-Lock Bypass (`[MSStore]` + `[ManifestAPI]`):**  
  Queries both your local Microsoft Store catalog and Microsoft's region-agnostic Global Store REST API. Find and download apps blocked in your region (such as US-only streaming apps or EU/EEA-restricted tools like Microsoft PC Manager) without changing your Windows region or using a VPN.
* **Smart Batch Auto-Install & Offline Deployment Kits:**  
  Every downloaded folder automatically includes:
  * **`install.bat`** — Visible all-users provisioned installer.
  * **`install_silent.bat`** — Zero-window background deployment script.
  * **`packages_included.txt`** — Detailed audit manifest with versions, file sizes, and timestamps.
  * **Instant "Install Now?" Prompt** — Optionally provision dependencies (`VCLibs`, `AppRuntime`, `UI.Xaml`, `NET.Native`) and install downloaded apps system-wide immediately after downloading.
* **Multi-App Kit Mode & Direct URL/ID Support:**  
  Queue multiple apps into a single reusable folder (`1,3` or `all`), or paste any `://microsoft.com` URL or `9NBL...` / `XP...` Product ID directly.
* **Resilient Direct CDN Engine:**  
  Features atomic `.part` downloads with automatic 3x retry, smart cache verification (skips already-downloaded files), live progress bars, and real-time transfer speed readouts (`Avg: MB/s`).

---

## Who It Is For

* **Windows 11 LTSC, Tiny11 & Custom/Debloated Builds:** Install official Store apps and codecs (like HEVC) on systems where the Microsoft Store app or Winget is removed or disabled.
* **Users Bypassing Regional Store Blocks:** Access official apps restricted to the US or other Store markets directly from any country.
* **IT Admins, Technicians & Ventoy Users:** Build self-contained USB offline app kits that provision software across all user accounts with one click—no Microsoft account sign-in required.

---

## Quick Start

1. Double-click **`WinStoreKit.exe`** (automatically requests Administrator privileges).
2. Choose a search source (**`3`** for Both Local + Global Store APIs is recommended).
3. Type an app name (e.g., `vlc`, `pc manager`, `hevc`) or paste a Store URL / Product ID.
4. Select one or multiple apps (`1`, `1,3`, or `all`) and choose whether to **install immediately** or keep the **offline kit folder** for later use.