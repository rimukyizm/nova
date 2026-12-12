<#
.SYNOPSIS
    Nova'yı derler, Velopack ile paketler; Setup.exe ve güncelleme paketlerini üretir.

.DESCRIPTION
    Her çalıştırmada sürüm otomatik artar (1.0.0 -> 1.0.1 ...). Paketler "releases"
    klasörüne yazılır. Kurulu Nova bu kaynağı denetler ve yeni sürümü kendiliğinden
    indirip kurar.

.EXAMPLE
    .\build\publish.ps1
    .\build\publish.ps1 -Version 1.2.0
    .\build\publish.ps1 -Install
    .\build\publish.ps1 -Feed https://github.com/rimukyizm/nova -GitHubToken (gh auth token)
#>
param(
    # Yeni sürüm numarası. Boşsa son sürümün yama numarası bir artırılır.
    [string]$Version,
    # Uygulamanın güncelleme arayacağı yer: klasör, web adresi veya GitHub deposu.
    # Bir kez verilirse build\update-feed.txt dosyasına kaydedilir ve hatırlanır.
    [string]$Feed,
    # Verilirse paketler GitHub Releases'a yüklenir (Feed bir GitHub deposu olmalı).
    [string]$GitHubToken,
    # Sürüm notu (Markdown). Boşsa build\notes\<sürüm>.md kullanılır.
    [string]$ReleaseNotes,
    # Paketlemeden sonra Setup.exe'yi çalıştır.
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$root       = Split-Path -Parent $PSScriptRoot
$project    = Join-Path $root 'src\Nova\Nova.csproj'
$publishDir = Join-Path $root 'artifacts\publish'
$releaseDir = Join-Path $root 'releases'
$assets     = Join-Path $root 'src\Nova\Assets'
$feedFile   = Join-Path $PSScriptRoot 'update-feed.txt'

if (-not $Feed -and (Test-Path $feedFile)) { $Feed = (Get-Content $feedFile -Raw).Trim() }
if (-not $Feed) { $Feed = $releaseDir }
Set-Content -Path $feedFile -Value $Feed -Encoding UTF8

New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
if (-not $Version) {
    $latest = [version]'0.0.0'
    Get-ChildItem $releaseDir -Filter 'Nova-*-full.nupkg' -ErrorAction SilentlyContinue | ForEach-Object {
        if ($_.Name -match '^Nova-(\d+\.\d+\.\d+)-full\.nupkg$') {
            $v = [version]$Matches[1]
            if ($v -gt $latest) { $latest = $v }
        }
    }
    if ($latest -eq [version]'0.0.0') { $Version = '1.0.0' }
    else { $Version = '{0}.{1}.{2}' -f $latest.Major, $latest.Minor, ($latest.Build + 1) }
}

Write-Host ''
Write-Host "  N O V A  ✦  sürüm $Version" -ForegroundColor Yellow
Write-Host "  Güncelleme kaynağı: $Feed" -ForegroundColor DarkGray
Write-Host ''

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) {
    Write-Host 'Velopack (vpk) kuruluyor…'
    dotnet tool install -g vpk | Out-Host
    $env:PATH += ";$env:USERPROFILE\.dotnet\tools"
}

if (-not $ReleaseNotes) {
    $candidate = Join-Path $PSScriptRoot "notes\$Version.md"
    if (Test-Path $candidate) { $ReleaseNotes = $candidate }
}

if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

Write-Host '1/3  Derleniyor…' -ForegroundColor Cyan
dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishReadyToRun=true -p:Version=$Version "-p:NovaUpdateFeed=$Feed" `
    -o $publishDir -nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw 'Derleme başarısız.' }

Write-Host '2/3  Paketleniyor (Setup.exe + güncelleme paketi)…' -ForegroundColor Cyan
vpk pack --packId Nova --packVersion $Version --packDir $publishDir --mainExe Nova.exe --runtime win-x64 `
    --packTitle 'Nova' --packAuthors 'NovaSpower' `
    --icon (Join-Path $assets 'nova.ico') --splashImage (Join-Path $assets 'splash.png') `
    --shortcuts 'Desktop,StartMenuRoot' --outputDir $releaseDir `
    $(if ($ReleaseNotes) { @('--releaseNotes', $ReleaseNotes) })
if ($LASTEXITCODE -ne 0) { throw 'Paketleme başarısız.' }

if ($GitHubToken) {
    if ($Feed -notlike '*github.com*') { throw 'GitHub yüklemesi için -Feed bir GitHub deposu olmalı.' }
    Write-Host '     GitHub Releases''a yükleniyor…' -ForegroundColor Cyan
    vpk upload github --repoUrl $Feed --token $GitHubToken --outputDir $releaseDir `
        --publish --releaseName "Nova $Version" --tag "v$Version"
    if ($LASTEXITCODE -ne 0) { throw 'GitHub yüklemesi başarısız.' }
    if ($ReleaseNotes -and (Get-Command gh -ErrorAction SilentlyContinue)) {
        $repo = ($Feed -replace '^https://github.com/', '').TrimEnd('/')
        gh release edit "v$Version" -R $repo --title "Nova $Version" --notes-file $ReleaseNotes | Out-Null
    }
}

Write-Host '3/3  Hazır.' -ForegroundColor Cyan
$setup = Get-ChildItem $releaseDir -Filter '*Setup.exe' | Select-Object -First 1
Copy-Item $setup.FullName (Join-Path $root 'Nova-Setup.exe') -Force

Write-Host ''
Write-Host "  Kurulum dosyası : $(Join-Path $root 'Nova-Setup.exe')" -ForegroundColor Green
Write-Host "  Güncellemeler   : $releaseDir" -ForegroundColor Green
Write-Host '  Kurulu Nova yeni sürümü birkaç saniye içinde (veya 3 saatte bir) bulup kendisi kurar.' -ForegroundColor DarkGray
Write-Host ''

if ($Install) { Start-Process (Join-Path $root 'Nova-Setup.exe') }
