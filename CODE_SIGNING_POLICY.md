# Code signing policy

The goal is to use free code signing provided by SignPath.io, with a certificate
issued to SignPath Foundation, after the project is accepted into the SignPath
Foundation open-source program.

## Roles

Until a GitHub organization/team is created:

- Committer and reviewer: project repository owner
- Signing approver: project repository owner

These role links must be replaced with the final public GitHub profile or team links
before applying to SignPath Foundation.

## Build provenance

Official binaries must be built from this public repository by GitHub-hosted Actions
runners. Locally built binaries are development builds and must not be presented as
official signed releases.

## Privacy

See [PRIVACY.md](PRIVACY.md).
