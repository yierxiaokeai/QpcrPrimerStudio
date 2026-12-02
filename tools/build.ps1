$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path $PSScriptRoot -Parent
$output = if ($args.Count -gt 0) { [IO.Path]::GetFullPath([string]$args[0], $repoRoot) } else { Join-Path $repoRoot 'artifacts/single-file' }
$output = [IO.Path]::TrimEndingDirectorySeparator($output)
$artifactRoot = [IO.Path]::GetFullPath((Join-Path $repoRoot 'artifacts'))
$archiveRoot = Join-Path $artifactRoot 'package-history'
function Assert-ArtifactPath([string] $path) {
    if (!$path.StartsWith($artifactRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Publish path must be inside project artifacts: $path"
    }
    for ($cursor = $path; $cursor -ne $repoRoot; $cursor = Split-Path -Parent $cursor) {
        $item = Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($null -ne $item -and (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint))) {
            throw "Publish path contains a file or linked directory: $cursor"
        }
    }
}
function Assert-PackageDestination {
    Assert-ArtifactPath $output
    if ($output -eq $archiveRoot -or $output.StartsWith($archiveRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The package archive cannot be a publication destination.'
    }
    if ((Test-Path -LiteralPath $output) -and (Get-ChildItem -LiteralPath $output -Force | Select-Object -First 1) -and
        !(Test-Path -LiteralPath (Join-Path $output 'PrimerStudio.exe') -PathType Leaf) -and
        !(Test-Path -LiteralPath (Join-Path $output 'QpcrPrimerStudio.exe') -PathType Leaf) -and
        !(Test-Path -LiteralPath (Join-Path $output 'build-manifest.json') -PathType Leaf)) {
        throw "Refusing to replace a non-package directory: $output"
    }
}
Assert-PackageDestination
$env:DOTNET_CLI_HOME = Join-Path $repoRoot '.cli'
$env:NUGET_PACKAGES = Join-Path $repoRoot '.packages'
foreach ($tool in 'primer3/primer3-2.6.1/src/primer3_core.exe','primer3/primer3-2.6.1/src/ntthal.exe','blast/ncbi-blast-2.14.0+/bin/blastn.exe','reference/node.exe') {
    if (!(Test-Path -LiteralPath (Join-Path $PSScriptRoot $tool))) { throw "Tool missing: $tool. Run setup-tools.ps1 first." }
}
dotnet restore (Join-Path $repoRoot 'QpcrPrimerStudio.sln') --locked-mode --configfile (Join-Path $repoRoot 'NuGet.Config')
if ($LASTEXITCODE -ne 0) { throw 'Dependency restore failed.' }
dotnet run --project (Join-Path $repoRoot 'tests/QpcrPrimerStudio.Checks') --no-restore -- $repoRoot
if ($LASTEXITCODE -ne 0) { throw 'Integration validation failed.' }
$id = [guid]::NewGuid().ToString('N')
$stage = Join-Path (Split-Path $output -Parent) ('.qpcr-stage-' + $id)
Assert-ArtifactPath $stage
[IO.Directory]::CreateDirectory($stage) | Out-Null
Write-Output "Building and verifying in: $stage"
dotnet publish (Join-Path $repoRoot 'src/QpcrPrimerStudio.Desktop') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=embedded -p:NuGetLockFilePath=packages.publish.lock.json -o $stage --configfile (Join-Path $repoRoot 'NuGet.Config')
if ($LASTEXITCODE -ne 0) { throw "Publish failed: $stage" }
if (@(Get-ChildItem -LiteralPath $stage -Recurse -File).Count -ne 1) { throw "Publish did not produce exactly one file: $stage" }
& (Join-Path $PSScriptRoot 'verify-package.ps1') $stage
Copy-Item -LiteralPath (Join-Path $repoRoot 'README.md') -Destination $stage
$files = @(Get-ChildItem -LiteralPath $stage -File -Recurse | ForEach-Object {
    [pscustomobject]@{ Path=[IO.Path]::GetRelativePath($stage,$_.FullName); Bytes=$_.Length }
})
$manifest = [pscustomobject]@{ BuiltAt=[datetimeoffset]::UtcNow.ToOffset([timespan]::FromHours(8)).ToString('O'); Framework='net10.0-windows'; RuntimeIdentifier='win-x64'; SingleFile=$true; SelfContained=$true; Compression=$true; Files=$files }
$manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $stage 'build-manifest.json') -Encoding UTF8
Assert-PackageDestination
Assert-ArtifactPath $stage
$backup = $null
if (Test-Path -LiteralPath $output) {
    $archive = Join-Path $archiveRoot ([datetimeoffset]::UtcNow.ToOffset([timespan]::FromHours(8)).ToString('yyyyMMdd-HHmmss-fff') + '-' + $id)
    $backup = Join-Path $archive (Split-Path $output -Leaf)
    Assert-ArtifactPath $backup
    [IO.Directory]::CreateDirectory($archive) | Out-Null
    [IO.Directory]::Move($output, $backup)
}
try {
    [IO.Directory]::Move($stage, $output)
} catch {
    $failure = $_
    if ($null -ne $backup) {
        try { [IO.Directory]::Move($backup, $output) }
        catch { throw "Package switch failed: $failure. Recovery failed: $_. Previous package: $backup. Candidate: $stage." }
    }
    throw "Package switch failed: $failure. Candidate retained: $stage"
}
Write-Output "Ready: $(Join-Path $output 'PrimerStudio.exe')"
