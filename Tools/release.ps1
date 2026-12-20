# Builds the game, packs dist/Racko-Windows.zip (a "Racko" folder with the game and a read-me) and
# dist/Racko-Linux.tar.gz (Linux / Steam Deck), and publishes a GitHub release on FancyDucky/Racko.
# Every copy of the game checks for the newest release when it starts and updates itself, so publishing is all it
# takes to update everyone.
#
#   Double-click Release.bat (asks for notes: bump + build + publish + commit + push).
#   powershell -File Tools/release.ps1 -Bump -Notes "What changed"   (0.1.0 -> 0.1.1, build, publish)
#   powershell -File Tools/release.ps1                                (publish the version in version.txt)
#   powershell -File Tools/release.ps1 -NoPublish                     (just make the zips, e.g. to send someone)
param([switch]$Bump, [switch]$NoPublish, [string]$Notes = "")
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$repo = 'FancyDucky/Racko'
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.6.9f1\Editor\Unity.exe'

$version = (Get-Content version.txt -Raw).Trim()
if ($Bump) {
    $parts = $version.Split('.')
    $parts[$parts.Length - 1] = [string]([int]$parts[$parts.Length - 1] + 1)
    $version = $parts -join '.'
    [IO.File]::WriteAllText((Join-Path $root 'version.txt'), "$version`n")
}
Write-Host "Racko $version"

foreach ($b in @(@('BuildWindows', 'build.log'), @('BuildLinux', 'build-linux.log'))) {
    $log = Join-Path $root $b[1]
    $p = Start-Process -FilePath $unity -ArgumentList @('-batchmode', '-quit', '-projectPath', "`"$root`"", '-executeMethod', "Racko.Editor.BuildScript.$($b[0])", '-logFile', "`"$log`"") -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw "$($b[0]) failed (exit $($p.ExitCode)); see $($b[1])" }
}

$dist = Join-Path $root 'dist'
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
$folder = Join-Path $dist 'Racko'
New-Item -ItemType Directory $folder | Out-Null
Copy-Item -Path (Join-Path $root 'Builds\Windows\*') -Destination $folder -Recurse
Get-ChildItem $folder -Directory | Where-Object { $_.Name -like '*DoNotShip*' } | Remove-Item -Recurse -Force
[IO.File]::WriteAllText((Join-Path $folder 'Read me.txt'), @"
Ten Up $version

PLAYING
  1. Keep this whole folder together (unzip it somewhere like Documents, not Program Files).
  2. Run Racko.exe. If Windows says "Windows protected your PC", click "More info" then "Run anyway"
     (the game isn't signed).
  3. The game updates itself: when a new version is out it says so, downloads it and restarts.

ONLINE (Steam)
  Have Steam running and logged in. "Host a game on Steam", then invite friends from the list (or with the
  Steam overlay). Friends can also use "Find games on Steam", or "Join game" from your name in their friends
  list. Steam will say you're playing "Spacewar": that's Valve's test app, used until the game has its own.

HOW TO PLAY
  Get your ten cards in order, lowest on the left to highest on the right. On your turn, click the deck or the
  pile to pick up its top card, then drop it on a slot in your rack (the card there goes on the pile), or drop
  a card from the deck back on the pile. Keys: D deck, P pile, 1-9 and 0 a slot, X throw away, Esc menu.
"@)
$zip = Join-Path $dist 'Racko-Windows.zip'
Compress-Archive -Path $folder -DestinationPath $zip -CompressionLevel Optimal
[IO.File]::WriteAllText((Join-Path $dist 'version.txt'), $version)
Write-Host "Made $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
python -I (Join-Path $PSScriptRoot 'pack-linux.py')
if ($LASTEXITCODE -ne 0) { throw "Packing the Linux build failed" }
$tar = Join-Path $dist 'Racko-Linux.tar.gz'

if ($NoPublish) { return }
if ($Notes -eq '') { $Notes = "Ten Up $version" }
gh release create "v$version" $zip $tar (Join-Path $dist 'version.txt') --repo $repo --title "Ten Up $version" --notes $Notes
if ($LASTEXITCODE -ne 0) { throw "Publishing the release failed" }
Write-Host "Published https://github.com/$repo/releases/tag/v$version"
