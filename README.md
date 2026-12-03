# WinStoreKit
Direct Microsoft Store Offline Package Builder &amp; Global App Fetcher (Geo-Lock Bypass + Batch Auto-Install)


  WinStoreKit v1.0 - Direct Microsoft Store Offline Package Builder
  Made by Thorenzz


OVERVIEW
--------
WinStoreKit v1.0 is a standalone, portable Windows 10/11 utility that
downloads official Microsoft Store packages (.msix, .appx, .msixbundle,
.appxbundle) and all required runtime dependencies directly from
Microsoft's official CDN servers—without needing the Microsoft Store
app or a Microsoft account.

HIGHLIGHTED FEATURES
--------------------
1. Global Geo-Lock Bypass
   Combines your local Microsoft Store catalog ([MSStore]) with
   Microsoft's global, region-agnostic Store REST API ([ManifestAPI]).
   Download US-only or region-blocked apps (such as EU/EEA-restricted
   Microsoft tools) without changing Windows region settings or using
   a VPN.

2. Smart Batch Auto-Install & Offline Deployment Kits
   Automatically generates ready-to-run batch installers inside every
   downloaded kit folder:
   - install.bat        : Visible all-users provisioned installer
   - install_silent.bat : Silent background installer for deployment
   - packages_included.txt : Audit log of all packages & versions
   Dependencies (VCLibs, AppRuntime, UI.Xaml, NET.Native) are
   automatically provisioned before apps, and an optional "Install Now?"
   prompt lets you deploy immediately after downloading.

3. Multi-App Kit Builder & Direct Link Support
   - Queue multiple apps at once (e.g., 1,3 or all) into one folder.
   - Add more apps into an existing kit folder at any time.
   - Paste any apps.microsoft.com link or Product ID (9NBL... / XP...).
   - Atomic .part downloads with 3x retry, cache skip, and live speed.

4. MS Store will detect installed app and update it as it was installed via store.

WHO IT IS FOR
-------------
* Windows 11 LTSC, Tiny11 & Debloated OS Users
  Install official Store apps and system codecs on stripped Windows
  installs where the Store or Winget is missing.

* Users Behind Regional Store Restrictions
  Download official Store packages locked to other regions directly.

* IT Admins, System Builders & Ventoy Toolkit Users
  Create portable offline app packs that provision software for all
  users on any Windows 10/11 PC with a single click.

USAGE
-----
1. Launch WinStoreKit.exe (runs with Administrator rights).
2. Pick Search Source [3] (Both Sources Combined).
3. Enter an app name, Store URL, or Product ID.
4. Select package number(s) to download, then choose whether to
   install immediately or save the offline kit folder.

   
🚀 What's Next (Upcoming Features)

Active development is underway on the next major updates for WinStoreKit:
• Modern Windows 11 GUI: Transitioning from a console utility to a sleek, native Windows 11 interface with live search cards, visual download queues, and one-click controls.
• Windows ISO Integration ($OEM$ / First-Boot Auto-Deploy): Automatically package your downloaded Store apps alongside a pre-configured first-boot setup script ready to drop straight into a custom Windows 10/11 installation ISO—so all your apps and dependencies are already installed automatically on first boot after a fresh install or reinstall.
