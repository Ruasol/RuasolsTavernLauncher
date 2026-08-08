# Static QA — 6.1 timeout hotfix

- Source update contains no `bin/` or `obj/` directories: PASS
- Launcher version set to 6.1: PASS
- .NET target remains `net8.0-windows`: PASS
- SharpCompress remains 0.50.4: PASS
- Archive API updated to `ArchiveFactory.OpenArchive`: PASS
- Single-file compression remains disabled: PASS
- Modpack SHA-256 metadata is fetched before the large archive: PASS
- Request retry/timeout logic present: PASS
- Silent downloaded-EXE replacement is not present: PASS
- GitHub Actions and SignPath policy files retained: PASS
- Windows WPF compilation in this environment: NOT RUN (no .NET SDK installed)
