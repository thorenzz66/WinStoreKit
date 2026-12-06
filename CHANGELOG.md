# WinStoreKit Changelog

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
