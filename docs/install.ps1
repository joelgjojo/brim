# Brim for Windows installer (beta) — https://github.com/joelgjojo/brim
#   irm https://joelgjojo.github.io/brim/install.ps1 | iex
#
# Downloads the newest Brim for Windows release, installs Brim.exe into
# %LOCALAPPDATA%\Programs\Brim (no admin needed), adds a Start menu shortcut and starts it.
# Files downloaded by PowerShell aren't marked as "from the internet", so SmartScreen doesn't block them.

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$ProgressPreference = 'SilentlyContinue'

function Say($m) { Write-Host "-> $m" -ForegroundColor Green }

$arch = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') { 'arm64' } else { 'x64' }

Say "Finding the latest Brim for Windows..."
try {
    # Assign first: piping Invoke-RestMethod directly passes the whole array as one object.
    $releases = Invoke-RestMethod 'https://api.github.com/repos/joelgjojo/brim/releases?per_page=30' -Headers @{ 'User-Agent' = 'brim-installer' }
    $tag = @($releases | Where-Object { $_.tag_name -like 'windows-v*' } | ForEach-Object { [string]$_.tag_name })[0]
} catch { $tag = $null }
if (-not $tag) { $tag = 'windows-v0.1.0-beta' }

$url = "https://github.com/joelgjojo/brim/releases/download/$tag/Brim-Windows-$arch.zip"
$dir = Join-Path $env:LOCALAPPDATA 'Programs\Brim'
$tmp = Join-Path $env:TEMP ("brim-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $tmp | Out-Null

try {
    Say "Downloading $tag ($arch, about 60 MB)..."
    Invoke-WebRequest -Uri $url -OutFile "$tmp\Brim.zip" -UseBasicParsing

    $running = Get-Process -Name Brim -ErrorAction SilentlyContinue
    if ($running) { Say "Closing the running Brim..."; $running | Stop-Process -Force; Start-Sleep -Milliseconds 800 }

    Say "Installing to $dir..."
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Expand-Archive -Path "$tmp\Brim.zip" -DestinationPath $dir -Force
    Get-ChildItem $dir | Unblock-File

    $lnk = Join-Path ([Environment]::GetFolderPath('Programs')) 'Brim.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $s = $shell.CreateShortcut($lnk)
    $s.TargetPath = Join-Path $dir 'Brim.exe'
    $s.Description = 'Edge controls for your touchpad'
    $s.Save()

    Start-Process (Join-Path $dir 'Brim.exe')
    Write-Host ""
    Write-Host "Done! Brim is in your system tray (click ^ next to the clock if you don't see it)." -ForegroundColor Green
    Write-Host "Right-click it -> Start with Windows, to launch it at login."
    Write-Host "To uninstall: quit Brim from the tray, then delete $dir and the 'Brim' Start menu shortcut."
}
finally {
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
