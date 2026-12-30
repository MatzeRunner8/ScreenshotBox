# Baut ScreenshotBox auf einem Windows-PC (Gegenstück zu build-windows.sh auf dem Mac): vier .exe nach dist\.
# Zählt BUILD_NUMBER hoch (-NoBump verhindert das). Vorher laufen die Kern-Tests (-NoTest überspringt sie).
# .NET-10-SDK: Parameter -Dotnet, sonst Umgebungsvariable SCREENSHOTBOX_DOTNET, ~\.dotnet, ..\optimizerDuck-src\dotnet-sdk-10.0.404 oder dotnet im PATH.
# Die Symbole app.ico und app-pic.ico entstehen nur auf dem Mac und werden hier unverändert benutzt.
param([switch]$NoBump, [switch]$NoTest, [string]$Dotnet)
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$Root = $PSScriptRoot

function Test-Sdk([string]$Exe) {
    try { return [bool](@(& $Exe --list-sdks) -match '^10\.') } catch { return $false }
}
if (-not $Dotnet) {
    foreach ($c in @($env:SCREENSHOTBOX_DOTNET, "$env:USERPROFILE\.dotnet\dotnet.exe", (Join-Path $Root '..\optimizerDuck-src\dotnet-sdk-10.0.404\dotnet.exe'), 'dotnet')) {
        if ($c -and (Test-Sdk $c)) { $Dotnet = $c; break }
    }
}
if (-not $Dotnet) { throw 'Kein .NET-10-SDK gefunden (Parameter -Dotnet oder Umgebungsvariable SCREENSHOTBOX_DOTNET).' }

# Zwischendateien vom Mac enthalten dortige Pfade und stören den Build hier.
foreach ($p in 'src\ScreenshotBox', 'src\ScreenshotBox.Core', 'tests\ScreenshotBox.Tests') {
    foreach ($d in 'obj', 'bin') {
        $dir = Join-Path $Root "$p\$d"
        if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    }
}

if (-not $NoTest) {
    $lines = @(& $Dotnet run --project (Join-Path $Root 'tests\ScreenshotBox.Tests') -v q | Where-Object { $_ })
    if ($LASTEXITCODE -ne 0) { $lines; throw 'Kern-Tests fehlgeschlagen' }
    $lines[-1]
}

$Version = (Get-Content (Join-Path $Root 'VERSION') -Raw).Trim()
$BuildFile = Join-Path $Root 'BUILD_NUMBER'
$Build = [int](Get-Content $BuildFile -Raw).Trim()
if (-not $NoBump) { $Build++; [IO.File]::WriteAllText($BuildFile, "$Build`n") }
$VerArgs = @("-p:Version=$Version.$Build", "-p:FileVersion=$Version.$Build", "-p:InformationalVersion=$Version (Build $Build)")

function Publish([string]$Folder, [string]$Exe, [string]$Dest, [string[]]$Extra) {
    $out = Join-Path $Root "build\$Folder"
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    $lines = & $Dotnet publish (Join-Path $Root 'src\ScreenshotBox') -c Release -r win-x64 -p:PublishSingleFile=true @VerArgs @Extra -o $out -v q
    if ($LASTEXITCODE -ne 0) { $lines; throw "Build fehlgeschlagen: $Dest" }
    Copy-Item (Join-Path $out $Exe) (Join-Path $Root "dist\$Dest") -Force
    Remove-Item $out -Recurse -Force
}
New-Item -ItemType Directory -Force (Join-Path $Root 'dist') | Out-Null
# Eigenständig (~37 MB, läuft ohne .NET-Installation) und klein (braucht die .NET Desktop Runtime 10 oder neuer).
$Self = @('--self-contained', 'true', '-p:IncludeAllContentForSelfExtract=true', '-p:PublishTrimmed=true', '-p:EnableCompressionInSingleFile=true')
$Small = @('--self-contained', 'false', '-p:RollForward=LatestMajor')
Publish 'publish' 'ScreenshotBox.exe' 'ScreenshotBox.exe' $Self
Publish 'publish-pic' 'ScreenShotBoxPIC.exe' 'ScreenShotBoxPIC.exe' ($Self + '-p:PicOnly=true')
Publish 'publish-net' 'ScreenshotBox.exe' 'ScreenshotBox-NET.exe' $Small
Publish 'publish-pic-net' 'ScreenShotBoxPIC.exe' 'ScreenShotBoxPIC-NET.exe' ($Small + '-p:PicOnly=true')
Get-Item (Join-Path $Root 'dist\*.exe') | Select-Object Name, Length, @{ n = 'Version'; e = { $_.VersionInfo.FileVersion } } | Format-Table -AutoSize
"Erstellt: ScreenshotBox für Windows $Version (Build $Build)"
