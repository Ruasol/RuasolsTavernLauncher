$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

$forbiddenDirectories = @("bin", "obj", ".vs", "artifacts", "publish")
$badDirs = Get-ChildItem $root -Directory -Recurse -Force |
    Where-Object { $forbiddenDirectories -contains $_.Name }

$forbiddenExtensions = @(".pfx", ".p12", ".p8", ".pem", ".key", ".snk")
$badFiles = Get-ChildItem $root -File -Recurse -Force |
    Where-Object { $forbiddenExtensions -contains $_.Extension.ToLowerInvariant() }

if ($badDirs) {
    $badDirs | ForEach-Object { Write-Error "Forbidden directory: $($_.FullName)" }
    throw "Build/runtime directories must not be committed."
}

if ($badFiles) {
    $badFiles | ForEach-Object { Write-Error "Possible signing key/secret: $($_.FullName)" }
    throw "Signing keys or secret files must not be committed."
}

Write-Host "Source tree verification passed."
