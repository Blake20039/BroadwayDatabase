# Builds one zip per Jellyfin version into dist, and adds them to a plugin catalog (manifest.json).
param(
    [string]$Dotnet = 'dotnet',
    [string]$Version = '1.0.0',
    [string]$RepositoryUrl = '',
    [string]$Changelog = 'See the release page.',
    [string]$Manifest = ''
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 1.2.3, not '$Version'" }

$guid = '5b0d6a5e-3c0f-4e0b-9a43-7c1e2f9d8b61'
$name = 'Broadway Database'
$description = 'Finds Broadway shows: cast by production, descriptions, dates and artwork.'
$owner = if ($RepositoryUrl) { $RepositoryUrl.TrimEnd('/').Split('/')[-2] } else { 'local' }
$timestamp = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')

# Jellyfin 12 also accepts the 10.11 build, so its own build needs the higher last number to be chosen.
$targets = @(
    @{ Framework = 'net9.0'; Abi = '10.11.0.0'; Label = 'jellyfin-10.11'; Version = "$Version.11" },
    @{ Framework = 'net10.0'; Abi = '12.0.0.0'; Label = 'jellyfin-12'; Version = "$Version.12" }
)
$project = Join-Path $PSScriptRoot 'Jellyfin.Plugin.Broadway'
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null

$entries = foreach ($t in $targets) {
    & $Dotnet build $project -c Release -f $t.Framework "-p:Version=$($t.Version)" "-p:ProjectPage=$RepositoryUrl" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

    $out = [IO.Path]::Combine($project, 'bin', 'Release', $t.Framework)
    $metaPath = Join-Path $out 'meta.json'
    $meta = [ordered]@{
        category = 'Metadata'; guid = $guid; name = $name; overview = 'Broadway show metadata'; description = $description
        owner = $owner; targetAbi = $t.Abi; version = $t.Version; changelog = $Changelog; timestamp = $timestamp
    } | ConvertTo-Json
    [IO.File]::WriteAllText($metaPath, $meta)

    # Jellyfin unpacks this into the plugin's own folder, so the files sit at the top of the zip.
    $zipName = "broadway-database-$Version-$($t.Label).zip"
    $zipPath = Join-Path $dist $zipName
    if (Test-Path $zipPath) { Remove-Item $zipPath }
    $zip = [IO.Compression.ZipFile]::Open($zipPath, 'Create')
    try {
        foreach ($file in 'Jellyfin.Plugin.Broadway.dll', 'YamlDotNet.dll', 'meta.json') {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $out $file), $file)
        }
    } finally { $zip.Dispose() }

    [ordered]@{
        version = $t.Version; changelog = $Changelog; targetAbi = $t.Abi
        sourceUrl = "$RepositoryUrl/releases/download/v$Version/$zipName"
        checksum = (Get-FileHash $zipPath -Algorithm MD5).Hash.ToLowerInvariant(); timestamp = $timestamp
    }
}

if ($Manifest) {
    if (-not $RepositoryUrl) { throw 'A catalog needs -RepositoryUrl' }
    $old = @()
    if (Test-Path $Manifest) {
        $catalog = Get-Content $Manifest -Raw | ConvertFrom-Json
        $old = @(@($catalog)[0].versions | Where-Object { $_ -and $_.version -notin $entries.version })
    }
    $plugin = [ordered]@{
        guid = $guid; name = $name; overview = 'Broadway show metadata'; description = $description
        owner = $owner; category = 'Metadata'; versions = @(@($entries)[-1..-2]) + $old
    }
    [IO.File]::WriteAllText($Manifest, (ConvertTo-Json -InputObject @($plugin) -Depth 6) + "`n")
}
Get-ChildItem $dist -Filter "broadway-database-$Version-*.zip" | Select-Object Name, Length
