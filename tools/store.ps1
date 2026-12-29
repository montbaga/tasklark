# Builds dist\store\Tasklark.msix, the package for the Microsoft Store. It is not signed: Microsoft signs it after its review.
# The three names are in Partner Center, under Product management > Product identity. Without them it is good for a try only.
param([string]$Name = 'Tasklark.Test', [string]$Publisher = 'CN=Tasklark Test', [string]$Shown = 'Tasklark Test')
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'dist\store'
$app = Join-Path $out 'app'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory $out | Out-Null
& (Join-Path $PSScriptRoot 'publish.ps1') -To $app

# The Store takes no first number of 0, so 0.6.0 is 1.6.0.0 there. The last number belongs to the Store.
$parts = "$(([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version)".Trim().Split('.')
$version = '{0}.{1}.{2}.0' -f (1 + $parts[0]), $parts[1], $parts[2]

# The program that runs the model comes along: a Store app is not to fetch programs later.
$runtime = (Get-Content (Join-Path $root 'src\Tasklark.Core\models.json') -Raw | ConvertFrom-Json).files | Where-Object id -eq 'llama-runtime'
$zip = Join-Path $out 'runtime.zip'
Invoke-WebRequest $runtime.url -OutFile $zip -UseBasicParsing
if ((Get-FileHash $zip).Hash -ne $runtime.sha256) { throw 'The program that runs the model did not arrive as expected.' }
$to = Join-Path $app $runtime.dest
Expand-Archive $zip $to
Remove-Item $zip
# Of its many programs Tasklark uses one.
Get-ChildItem $to -Filter *.exe | Where-Object Name -ne 'llama-server.exe' | Remove-Item
Get-ChildItem $to -Filter *-impl.dll | Where-Object Name -ne 'llama-server-impl.dll' | Remove-Item

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet -or -not (& $dotnet --list-sdks | Where-Object { $_ -like '10.*' })) { $dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" }
$fetch = Join-Path $root 'store\tools.csproj'
& $dotnet restore $fetch -v q
if ($LASTEXITCODE -ne 0) { throw 'The packaging tools could not be fetched.' }
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$env:USERPROFILE\.nuget\packages" }
$wanted = ([xml](Get-Content $fetch)).Project.ItemGroup.PackageDownload.Version.Trim('[]')
$bin = (Get-ChildItem "$packages\microsoft.windows.sdk.buildtools\$wanted\bin\*\x64\makeappx.exe" | Select-Object -First 1).DirectoryName

# The pictures and the list of them. That tool takes every file it sees for a picture, so it works in a folder of its own.
$look = Join-Path $out 'look'
New-Item -ItemType Directory (Join-Path $look 'Images') | Out-Null
& (Join-Path $PSScriptRoot 'make-icon.ps1') -Store (Join-Path $look 'Images')
$manifest = [IO.File]::ReadAllText((Join-Path $root 'store\AppxManifest.xml'))
foreach ($fill in @{ name = $Name; publisher = $Publisher; shown = $Shown; version = $version }.GetEnumerator()) { $manifest = $manifest.Replace("{$($fill.Key)}", [Security.SecurityElement]::Escape($fill.Value)) }
[IO.File]::WriteAllText((Join-Path $look 'AppxManifest.xml'), $manifest)
$config = Join-Path $out 'pri.xml'
& "$bin\makepri.exe" createconfig /cf $config /dq en-us /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makepri made no settings.' }
$xml = [xml](Get-Content $config)
# Else the sizes would go to packages of their own.
$split = $xml.SelectSingleNode('/resources/packaging')
if ($split) { $split.ParentNode.RemoveChild($split) | Out-Null; $xml.Save($config) }
& "$bin\makepri.exe" new /pr $look /cf $config /mn (Join-Path $look 'AppxManifest.xml') /of (Join-Path $look 'resources.pri') /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makepri could not list the pictures.' }
Copy-Item (Join-Path $look '*') $app -Recurse

$file = Join-Path $out 'Tasklark.msix'
$said = & "$bin\makeappx.exe" pack /d $app /p $file /o
if ($LASTEXITCODE -ne 0) { $said | Select-Object -Last 12 | Write-Host; throw 'The package was not made.' }
Remove-Item $look, $config -Recurse
"{0}: version {1}, {2:0} MB, SHA-256 {3}" -f $file, $version, ((Get-Item $file).Length / 1MB), (Get-FileHash $file).Hash.ToLower()
