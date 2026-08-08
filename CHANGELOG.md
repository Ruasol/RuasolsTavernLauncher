# Changelog

## 6.0.0 — public source preparation

- Prepared a clean open-source repository layout.
- Removed build output and runtime data from source distribution.
- Changed launcher self-update behavior to open the official download page instead of
  silently replacing the running executable through a hidden command script.
- Added SHA-256 verification for modpack archives.
- Changed internal file comparisons from SHA-1 to SHA-256.
- Added deterministic GitHub Actions build and release hashes.
- Updated the project target to .NET 8 for maintained runtime support.
