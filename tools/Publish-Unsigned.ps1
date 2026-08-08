param(
    [ValidateSet("win-x64")]
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root "artifacts/$Runtime"

Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue

dotnet publish (Join-Path $root "src/RuasolsTavernClient/RuasolsTavernClient.csproj") `
    --configuration Release `
    --runtime $Runtime `
    --self-contained true `
    --output $out `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=false

$exe = Join-Path $out "RuasolsTavern.exe"
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  RuasolsTavern.exe" | Set-Content "$exe.sha256" -Encoding ascii
Write-Host "Published: $exe"
