$ErrorActionPreference = 'Stop'
# Exercise the publication boundary with a tiny synthetic package and the real Windows directory moves.
$root = Split-Path $PSScriptRoot -Parent
$fixture = Join-Path $root ('artifacts/promotion-checks/' + [guid]::NewGuid().ToString('N'))
$tools = Join-Path $fixture 'tools'
foreach ($path in 'primer3/primer3-2.6.1/src/primer3_core.exe','primer3/primer3-2.6.1/src/ntthal.exe','blast/ncbi-blast-2.14.0+/bin/blastn.exe','reference/node.exe') {
    $file = Join-Path $tools $path
    [IO.Directory]::CreateDirectory((Split-Path $file -Parent)) | Out-Null
    [IO.File]::WriteAllText($file, 'fixture')
}
$build = Join-Path $tools 'build.ps1'
Copy-Item -LiteralPath (Join-Path $root 'tools/build.ps1') -Destination $build
[IO.File]::WriteAllText((Join-Path $fixture 'README.md'), 'fixture')
$state = @{ Mode = 'Pass'; Version = 'first'; Stage = $null }
function dotnet {
    if ($args[0] -eq 'publish') {
        $state.Stage = $args[[array]::IndexOf($args, '-o') + 1]
        [IO.File]::WriteAllText((Join-Path $state.Stage 'PrimerStudio.exe'), $state.Version)
    }
    $global:LASTEXITCODE = 0
}
@'
$ErrorActionPreference = 'Stop'
if ($state.Mode -eq 'Reject') { throw 'Injected verification failure.' }
'@ | Set-Content -LiteralPath (Join-Path $tools 'verify-package.ps1') -Encoding UTF8
function Check([bool]$condition, [string]$message) { if (!$condition) { throw $message }; Write-Output "PASS $message" }
function Expect-Failure([scriptblock]$action, [string]$match) {
    try { & $action | Out-Null } catch { if ($_.Exception.Message -notlike "*$match*") { throw }; return }
    throw "Expected failure: $match"
}
$oldCli = $env:DOTNET_CLI_HOME; $oldCache = $env:NUGET_PACKAGES
try {
    & $build | Out-Null
    $stable = Join-Path $fixture 'artifacts/single-file/PrimerStudio.exe'
    Check ([IO.File]::ReadAllText($stable) -eq 'first') 'default output installs the new package'
    $state.Mode = 'Reject'; $state.Version = 'second'
    Expect-Failure { & $build } 'Injected verification failure'
    Check (([IO.File]::ReadAllText($stable) -eq 'first') -and (Test-Path -LiteralPath $state.Stage)) 'failed verification leaves the original available and retains evidence'
    $state.Mode = 'Pass'
    # Make only the new source directory unavailable at the instant of the real promotion call.
    $line = (Select-String -LiteralPath $build -SimpleMatch '[IO.Directory]::Move($stage, $output)' -Encoding UTF8).LineNumber
    $inject = Set-PSBreakpoint -Script $build -Line $line -Action {
        $p = [IO.Path]::GetFullPath($state.Stage)
        if (!$p.StartsWith((Join-Path $fixture 'artifacts/.qpcr-stage-'), [StringComparison]::OrdinalIgnoreCase)) { throw 'Unexpected simulated failure path.' }
        [IO.Directory]::Move($p, $p + '.unavailable')
    }
    try { Expect-Failure { & $build } 'Package switch failed:' } finally { Remove-PSBreakpoint -Breakpoint $inject }
    Check (([IO.File]::ReadAllText($stable) -eq 'first') -and (Test-Path -LiteralPath (Join-Path ($state.Stage + '.unavailable') 'build-manifest.json'))) 'failed promotion restores the original path and retains the verified candidate'
    $state.Mode = 'Pass'
    & $build | Out-Null
    Check (([IO.File]::ReadAllText($stable) -eq 'second') -and (@(Get-ChildItem -LiteralPath (Join-Path $fixture 'artifacts/package-history') -Filter 'PrimerStudio.exe' -File -Recurse).Count -eq 1)) 'successful replacement archives the previous package'
    & $build 'artifacts/special/accepted' | Out-Null
    Check (Test-Path -LiteralPath (Join-Path $fixture 'artifacts/special/accepted/build-manifest.json')) 'nested explicit destination is supported'
    $legacy = Join-Path $fixture 'artifacts/legacy'
    [IO.Directory]::CreateDirectory($legacy) | Out-Null
    [IO.File]::WriteAllText((Join-Path $legacy 'QpcrPrimerStudio.exe'), 'previous name')
    & $build 'artifacts/legacy' | Out-Null
    Check ((Test-Path -LiteralPath (Join-Path $legacy 'PrimerStudio.exe')) -and
        (@(Get-ChildItem -LiteralPath (Join-Path $fixture 'artifacts/package-history') -Filter 'QpcrPrimerStudio.exe' -File -Recurse).Count -eq 1)) 'renamed product preserves the previous executable in package history'
    Expect-Failure { & $build 'artifacts' } 'inside project artifacts'
    Expect-Failure { & $build 'artifacts/../tools' } 'inside project artifacts'
    Expect-Failure { & $build 'artifacts/package-history/subdir' } 'cannot be a publication destination'
    Expect-Failure { & $build 'artifacts/special' } 'non-package directory'
    Write-Output "PASS out-of-scope, archive and unrelated destinations rejected. Evidence: $fixture"
} finally {
    $env:DOTNET_CLI_HOME = $oldCli; $env:NUGET_PACKAGES = $oldCache
}
