<#
.SYNOPSIS
    Builds a self-contained Windows package of News Accumulator for testers.

.DESCRIPTION
    Produces dist\NewsAccumulator-windows-<date>.zip containing a "News Accumulator" folder with:
      - News Accumulator.exe   the app, the .NET runtime and SQLite in one file (no install needed)
      - wwwroot\, sources.json, appsettings*.json
      - How to run.txt
    Testers unzip it and double-click the .exe; the site opens in their browser at http://localhost:5080.
    The tester-only settings (port, open the browser) go in appsettings.Production.json inside the package
    only, so `dotnet run` and the Docker image are unaffected.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\package-windows.ps1
#>
param(
    [string]$Port = "5080",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"
$appDir = Join-Path $dist "build\News Accumulator"
$stamp = Get-Date -Format "yyyy-MM-dd"
$zip = Join-Path $dist "NewsAccumulator-windows-$stamp.zip"

if (Test-Path (Join-Path $dist "build")) { Remove-Item -Recurse -Force (Join-Path $dist "build") }
New-Item -ItemType Directory -Force $appDir | Out-Null

Write-Host "Publishing self-contained $Runtime build..."
dotnet publish (Join-Path $root "src\NewsAccumulator.Web\NewsAccumulator.Web.csproj") `
    -c Release -r $Runtime --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:AssemblyName="News Accumulator" `
    -o $appDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

# IIS hosting file; not used when the .exe runs on its own.
Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $appDir "web.config")

# Tester-only settings: a fixed local port, and open the browser on start.
@"
{
  "Urls": "http://localhost:$Port",
  "Launch": { "OpenBrowser": true }
}
"@ | Set-Content -Encoding utf8 (Join-Path $appDir "appsettings.Production.json")

@"
News Accumulator - test build ($stamp)
=====================================

Australian news grouped by story and tagged by who owns each outlet.

HOW TO RUN
1. Unzip this folder anywhere (for example your Desktop). Keep all the files together.
2. Double-click "News Accumulator.exe".
3. Windows may say "Windows protected your PC" because this test build isn't signed.
   Click "More info", then "Run anyway".
4. A black window opens and your browser opens http://localhost:$Port
   The first time, give it about 20 seconds to fetch the news, then refresh the page.

Keep the black window open while you use the site. Close it to stop the app.

GOOD TO KNOW
- Nothing is installed. Your copy keeps its own news database in the "db" folder next to the program.
  Delete that folder to start fresh.
- The app needs internet access to fetch the news feeds, and refreshes them every 15 minutes while running.
- If the browser doesn't open, go to http://localhost:$Port yourself.
- If it says the address is already in use, another program is using port $Port. Close the black window,
  open appsettings.Production.json in Notepad, change $Port to another number (e.g. 5081), save, and try again.
- "Show news near me" asks your browser for your location; it's only used to sort stories and never
  leaves your computer except to this local app.

Please send feedback, screenshots and anything that looks wrong to whoever sent you this build.
"@ | Set-Content -Encoding utf8 (Join-Path $appDir "How to run.txt")

if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path $appDir -DestinationPath $zip
$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host ""
Write-Host "Package ready: $zip ($size MB)"
