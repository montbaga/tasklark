# Builds dist\Tasklark, a folder that runs on any 64-bit Windows 10 (2004 or later) or 11 without installing .NET.
# -Zip also packs it as dist\Tasklark-win-x64.zip, -Setup also makes dist\Tasklark-Setup.exe, the one file to download.
# -To names another folder for the app.
param([switch]$Zip, [switch]$Setup, [string]$To)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet -or -not (& $dotnet --list-sdks | Where-Object { $_ -like '10.*' })) { $dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" }
if (-not (Test-Path $dotnet)) { throw 'The .NET 10 SDK is needed: https://dotnet.microsoft.com/download' }

$out = if ($To) { $To } else { Join-Path $root 'dist\Tasklark' }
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
$file = Join-Path $root 'dist\Tasklark-win-x64.zip'
if ($Zip -or $Setup) {
    if (Test-Path $file) { Remove-Item $file }
    Compress-Archive $out $file
    "{0}: {1:0} MB, SHA-256 {2}" -f $file, ((Get-Item $file).Length / 1MB), (Get-FileHash $file).Hash.ToLower()
}
if ($Setup) {
    $tool = Join-Path $root 'dist\setup'
    if (Test-Path $tool) { Remove-Item $tool -Recurse -Force }
    & $dotnet publish (Join-Path $root 'src\Tasklark.Setup') -c Release -o $tool -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw 'The setup failed to build.' }
    $exe = Join-Path $root 'dist\Tasklark-Setup.exe'
    Copy-Item (Join-Path $tool 'Tasklark-Setup.exe') $exe -Force
    Remove-Item $tool -Recurse -Force
    # The zip goes at its end, then the length of the zip and the mark the setup looks for.
    $whole = [IO.File]::Open($exe, 'Append')
    try {
        $from = [IO.File]::OpenRead($file)
        try { $from.CopyTo($whole) } finally { $from.Dispose() }
        $whole.Write([BitConverter]::GetBytes([long](Get-Item $file).Length), 0, 8)
        $whole.Write([Text.Encoding]::ASCII.GetBytes('TLSETUP1'), 0, 8)
    } finally { $whole.Dispose() }
    "{0}: {1:0} MB, SHA-256 {2}" -f $exe, ((Get-Item $exe).Length / 1MB), (Get-FileHash $exe).Hash.ToLower()
}
