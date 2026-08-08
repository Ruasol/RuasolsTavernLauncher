# Security Policy

## Reporting a vulnerability

Do not publish credentials, access tokens or exploit details in a public issue.
Contact the project owner through the official Ruasol's Tavern website and include:

- affected launcher version;
- clear reproduction steps;
- expected impact;
- relevant logs with access tokens and personal data removed.

## Release security

- Release binaries are built by GitHub Actions from the public repository.
- Signing keys are never stored in this repository.
- Modpack downloads are accepted only when the published SHA-256 value matches.
- The launcher does not silently download and execute replacement launcher EXEs.
