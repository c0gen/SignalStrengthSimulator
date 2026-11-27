param([switch]$Publish)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$dotnet = 'dotnet'
if (Test-Path .tools/dotnet/dotnet.exe) { $dotnet = (Resolve-Path .tools/dotnet/dotnet.exe).Path }
$env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.tools/cli'
$env:NUGET_PACKAGES = Join-Path $PSScriptRoot '.tools/packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ($Publish) {
    & $dotnet publish SignalStrength.csproj -c Release -r win-x64 --self-contained true -o artifacts/FieldAtlas
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    $releaseDirectory = Join-Path $PSScriptRoot 'artifacts/FieldAtlas'
    Copy-Item -LiteralPath README.md -Destination $releaseDirectory
    $runtime = Get-Content -Raw (Join-Path $releaseDirectory 'FieldAtlas.runtimeconfig.json') | ConvertFrom-Json
    foreach ($framework in $runtime.runtimeOptions.includedFrameworks) {
        $noticePrefix = $framework.name
        $packDirectory = Join-Path $env:NUGET_PACKAGES "$noticePrefix.Runtime.win-x64/$($framework.version)"
        Get-ChildItem -LiteralPath $packDirectory -File |
            Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)(\.TXT)?$' |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $releaseDirectory "$noticePrefix-$($_.Name)") }
    }
    $archive = Join-Path $PSScriptRoot 'artifacts/FieldAtlas-win-x64.zip'
    $temporaryArchive = "$archive.$([guid]::NewGuid()).tmp"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    try {
        [IO.Compression.ZipFile]::CreateFromDirectory($releaseDirectory, $temporaryArchive)
        if ([IO.File]::Exists($archive)) { [IO.File]::Replace($temporaryArchive, $archive, [System.Management.Automation.Language.NullString]::Value) }
        else { [IO.File]::Move($temporaryArchive, $archive) }
    } finally {
        if ([IO.File]::Exists($temporaryArchive)) { [IO.File]::Delete($temporaryArchive) }
    }
    Write-Host "Release archive: $archive"
} else {
    & $dotnet build SignalStrength.csproj -c Release
}
exit $LASTEXITCODE
