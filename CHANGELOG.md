# Changelog

## 6.1.0 - Timeout hotfix

- Added retry and longer timeout handling for version, hash and archive requests.
- Fetches the small SHA-256 metadata before downloading the full modpack archive.
- Keeps the existing installation intact until the replacement archive is downloaded, verified and extracted.
- Keeps browser-based launcher updates to avoid executing unverified downloaded EXE files.
- Uses SharpCompress 0.50.4 and uncompressed single-file publishing to reduce security and antivirus risk.

## 6.0.0 — public source preparation

- Prepared a clean open-source repository layout.
- Removed build output and runtime data from source distribution.
- Changed launcher self-update behavior to open the official download page instead of
  silently replacing the running executable through a hidden command script.
- Added SHA-256 verification for modpack archives.
- Changed internal file comparisons from SHA-1 to SHA-256.
- Added deterministic GitHub Actions build and release hashes.
- Updated the project target to .NET 8 for maintained runtime support.
