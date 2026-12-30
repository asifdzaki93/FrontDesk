param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Notes = "Pembaruan SIMPOS FrontDesk",
    [switch]$Upload
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$csproj = Join-Path $repoRoot "FrontDesk\FrontDesk.csproj"
$pubDir = Join-Path $repoRoot "_publish"
$outDir = Join-Path $repoRoot "_releases"
$zipName = "SIMPOSFrontDesk-v$Version-win-x64.zip"
$zipPath = Join-Path $outDir $zipName
$shaPath = Join-Path $outDir "SIMPOSFrontDesk-v$Version-win-x64.sha256"

Write-Host "==> Update versi ke $Version di FrontDesk.csproj" -ForegroundColor Cyan
$xml = Get-Content $csproj -Raw
$xml = [regex]::Replace($xml, "<Version>.*?</Version>", "<Version>$Version</Version>")
Set-Content $csproj $xml -Encoding UTF8

if (Test-Path $pubDir) { Remove-Item $pubDir -Recurse -Force }
if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

Write-Host "==> Publish FrontDesk (Release | win-x64 self-contained)" -ForegroundColor Cyan
dotnet publish $csproj -c Release -r win-x64 --self-contained true -o $pubDir --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "==> Paket ZIP + SHA-256" -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($pubDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

$hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash
Set-Content $shaPath "$hash  $zipName" -Encoding ASCII

Write-Host "==> Rilis selesai di: $outDir" -ForegroundColor Green
Get-ChildItem $outDir | Select-Object Name, @{N="SizeMB";E={[math]::Round($_.Length/1MB,2)}}
Write-Host "    SHA-256: $hash"

if ($Upload) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        Write-Host "GitHub CLI ('gh') belum terpasang." -ForegroundColor Yellow
        exit 0
    }
    gh release create "v$Version" $zipPath $shaPath -R asifdzaki93/FrontDesk --title "SIMPOS FrontDesk v$Version" --notes $Notes
}
