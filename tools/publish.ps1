# Builds dist\Tasklark, a folder that runs on any 64-bit Windows 10 (2004 or later) or 11 without installing .NET.
param([switch]$Zip)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet -or -not (& $dotnet --list-sdks | Where-Object { $_ -like '10.*' })) { $dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" }
if (-not (Test-Path $dotnet)) { throw 'The .NET 10 SDK is needed: https://dotnet.microsoft.com/download' }

$out = Join-Path $root 'dist\Tasklark'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
& $dotnet publish (Join-Path $root 'src\Tasklark') -c Release -r win-x64 --self-contained true -p:DebugType=none -p:PublishReadyToRun=true -o $out -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'THIRD_PARTY_NOTICES.md'), (Join-Path $root 'licenses') $out -Recurse
# .NET is in the folder, so its own notices go along.
$net = (Get-Content (Join-Path $out 'Tasklark.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App'
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$env:USERPROFILE\.nuget\packages" }
Copy-Item "$packages\microsoft.netcore.app.runtime.win-x64\$($net.version)\THIRD-PARTY-NOTICES.TXT" (Join-Path $out 'licenses\dotnet.txt')
$bytes = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum
"{0}: {1:0} MB" -f $out, ($bytes / 1MB)
if ($Zip) {
    $file = Join-Path $root 'dist\Tasklark-win-x64.zip'
    if (Test-Path $file) { Remove-Item $file }
    Compress-Archive $out $file
    "{0}: {1:0} MB, SHA-256 {2}" -f $file, ((Get-Item $file).Length / 1MB), (Get-FileHash $file).Hash.ToLower()
}
