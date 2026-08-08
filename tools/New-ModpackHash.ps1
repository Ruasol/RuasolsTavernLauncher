param(
    [Parameter(Mandatory = $true)]
    [string]$ArchivePath,

    [string]$OutputPath
)

$ErrorActionPreference = "Stop"
$archive = Resolve-Path $ArchivePath
if (-not $OutputPath) {
    $OutputPath = "$($archive.Path).sha256"
}

$hash = (Get-FileHash $archive.Path -Algorithm SHA256).Hash.ToLowerInvariant()
$fileName = [System.IO.Path]::GetFileName($archive.Path)
"$hash  $fileName" | Set-Content $OutputPath -Encoding ascii
Write-Host "Created: $OutputPath"
Write-Host "SHA-256: $hash"
