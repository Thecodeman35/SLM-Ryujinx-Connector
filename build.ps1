param([switch]$Launch)
Clear-Host
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'Install the .NET 10 SDK first, then rerun this script.'
}

# Verify that extraction replaced the source files as well as this script.
$manifest = Join-Path $PSScriptRoot 'source-sha256.json'
if (-not (Test-Path -LiteralPath $manifest)) { throw 'Build 50 source manifest missing. Extract the complete ZIP with overwrite enabled.' }
$hashes = Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json
foreach ($entry in $hashes.PSObject.Properties) {
    $file = Join-Path $PSScriptRoot $entry.Name
    if (-not (Test-Path -LiteralPath $file)) { throw "Build 50 source missing: $($entry.Name)" }
    $actual = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    if ($actual -ne $entry.Value) { throw "Mixed source versions: $($entry.Name). Extract the complete Build 50 ZIP with overwrite enabled." }
}
Write-Host 'Build 50 source files verified.'

dotnet publish .\SLMDesktopConnector.csproj -c Release -r win-x64 --self-contained true --source https://api.nuget.org/v3/index.json -p:DebugType=None -p:DebugSymbols=false -o .\publish-python
if ($LASTEXITCODE -ne 0) { throw "Publish failed with exit code $LASTEXITCODE" }

# Python's official 64-bit NuGet distribution runs from an application folder.
# It does not require a system Python installation or changes to PATH.
$tools = Join-Path $PSScriptRoot 'publish-python\tools'
$runtime = Join-Path $tools 'python-runtime'
$python = Join-Path $runtime 'python.exe'
New-Item -ItemType Directory -Force -Path $tools | Out-Null
if (-not (Test-Path -LiteralPath $python)) {
    if (Test-Path -LiteralPath $runtime) {
        throw "Incomplete runtime folder: $runtime. Rename it and rerun build.ps1."
    }
    $staging = Join-Path $tools ('slm-python-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $staging | Out-Null
    try {
        $archive = Join-Path $staging 'python.zip'
        $expanded = Join-Path $staging 'expanded'
        Write-Host 'Downloading the official 64-bit Python 3.11.9 NuGet package...'
        Invoke-WebRequest -Uri 'https://api.nuget.org/v3-flatcontainer/python/3.11.9/python.3.11.9.nupkg' -OutFile $archive
        Expand-Archive -LiteralPath $archive -DestinationPath $expanded
        $source = Join-Path $expanded 'tools'
        if (-not (Test-Path -LiteralPath (Join-Path $source 'python.exe'))) {
            throw 'The Python package did not contain tools\python.exe.'
        }
        Move-Item -LiteralPath $source -Destination $runtime
    } finally {
        Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
    }
}
& $python -I -c "import sys, struct; sys.exit(0 if sys.version_info[:2] == (3, 11) and struct.calcsize('P') == 8 else 1)"
if ($LASTEXITCODE -ne 0) { throw "Python runtime failed its check: $python" }
& $python -I -m ensurepip --upgrade
if ($LASTEXITCODE -ne 0) { throw 'Could not initialize pip in the private Python runtime.' }
& $python -I -m pip install --no-compile --disable-pip-version-check 'nsz==5.0.0'
if ($LASTEXITCODE -ne 0) { throw 'Installing NSZ failed.' }
& $python -I -c 'import nsz; assert callable(nsz.main)'
if ($LASTEXITCODE -ne 0) { throw 'NSZ runtime import failed.' }
$app = Join-Path $PSScriptRoot 'publish-python\SLM Connector.exe'
if (-not (Test-Path -LiteralPath $app)) { throw "Published application missing: $app" }
$version = (Get-Item -LiteralPath $app).VersionInfo.FileVersion
if ($version -ne '50.0.0.0') { throw "Unexpected published application version: $version" }
Write-Host "Published build 50 to $app"
Write-Host "File version: $version"
if ($Launch) { Start-Process -FilePath $app -WorkingDirectory (Split-Path -Parent $app) }
