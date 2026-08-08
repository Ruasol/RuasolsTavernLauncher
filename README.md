# Ruasol's Tavern Launcher

Open-source Windows launcher for the Ruasol's Tavern Minecraft 1.16.5 / Forge 36.2.39 server.

## Features

- Offline nickname and optional Microsoft device-code sign-in
- Modpack installation, repair and version checks
- SHA-256 validation of the downloaded modpack archive
- Preservation of user saves, screenshots, options and JourneyMap data during updates
- Configurable memory, Java path, resolution and launcher behavior
- Direct connection to the Ruasol's Tavern server

The Minecraft server, server-side code and downloadable modpack are not part of this
repository. This repository contains only the launcher source and bundled launcher artwork.

## Build

Requirements:

- Windows 10/11
- Visual Studio 2022 with the **.NET desktop development** workload, or .NET 8 SDK

From PowerShell:

```powershell
./tools/Publish-Unsigned.ps1
```

The unsigned portable executable is created at:

```text
artifacts/win-x64/RuasolsTavern.exe
```

Do not distribute files directly from `bin/` or `obj/`.

## Required server files

The launcher expects these HTTPS endpoints from `ClientConfig.cs`:

```text
/indir/Ruasol 2.rar
/indir/Ruasol 2.rar.sha256
/indir/surum.txt
/indir/launcher_surum.txt
/launcher/indir
```

Generate the modpack hash after every modpack update:

```powershell
./tools/New-ModpackHash.ps1 -ArchivePath "C:\path\to\Ruasol 2.rar"
```

Upload both the RAR and the generated `.sha256` file. Never edit the RAR after generating
its hash; regenerate and upload the hash whenever the archive changes.

## Official builds and code signing

Official builds are intended to be produced by GitHub Actions. The project will apply to
the SignPath Foundation open-source program after a public release exists. See:

- [Code signing policy](CODE_SIGNING_POLICY.md)
- [GitHub and SignPath setup](docs/GITHUB_AND_SIGNPATH_TR.md)
- [Release checklist](docs/RELEASE_CHECKLIST_TR.md)

## Privacy and security

- [Privacy policy](PRIVACY.md)
- [Security policy](SECURITY.md)

## License

GNU General Public License v3.0. See [LICENSE](LICENSE).
