# WinStoreKit Changelog

## [2.0.1 Alpha] - 2026-12-06

### Added
- New WPF desktop application built with .NET 10.
- Download Center with Microsoft Store search and download queue.
- Offline Collection Builder for reusable application packages.
- Generated installation scripts for current-user, all-users provisioning where supported, and silent installation.
- Settings page with system-wide Microsoft Store automatic-update control.
- Registry backup and preservation when changing Store update policy.
- Light and dark themes.
- Updated V2.0.1 screenshots for Download Center and Settings.

### Changed
- Improved desktop application navigation and interface.
- Expanded offline package workflow in the V2 desktop application.

### Development Status
- Download Center and Settings are functional.
- Discover, Categories, My Library and Updates remain UI placeholders under development.

## [1.1.0] - 2026-12-06

### Added
- Three-state Store app eligibility verification: Free, Paid, and Unverified.
- Eligibility status displayed alongside search results.
- Direct Store product ID eligibility reporting.

### Changed
- Paid and unverified apps remain visible in search results but are blocked from downloading.
- Selecting `all` now selects only verified-free apps.
- Manual selection allows downloads only for verified-free apps.
- Direct Store ID lookups block products whose free status cannot be verified.

### Preserved
- Free apps with in-app purchases remain eligible.
- Existing offline package download and dependency resolution pipeline.
- Offline installer generation, including install scripts and package manifests.
