param([string]$ArtifactsDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) 'artifacts'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Drawing
$artifactsPath = (Resolve-Path -LiteralPath $ArtifactsDirectory).Path
$exePath = Join-Path $artifactsPath 'AppleMusicRPC.exe'
$zipPath = Join-Path $artifactsPath 'AppleMusicRPC-win-x64.zip'

foreach ($line in Get-Content -LiteralPath (Join-Path $artifactsPath 'SHA256SUMS.txt')) {
    if ($line -notmatch '^([0-9a-f]{64})  (AppleMusicRPC\.exe|AppleMusicRPC-win-x64\.zip)$') {
        throw 'Invalid checksum entry'
    }
    $expectedHash = $Matches[1]
    $name = $Matches[2]
    if ((Get-FileHash -LiteralPath (Join-Path $artifactsPath $name) -Algorithm SHA256).Hash -ne $expectedHash) {
        throw "Checksum mismatch: $name"
    }
}
Write-Output 'PASS: release checksums match'

$archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $entries = @($archive.Entries | Where-Object Name | ForEach-Object { $_.FullName.Replace('\', '/') })
    $expected = @('AppleMusicRPC.exe', 'README.txt', 'Start.cmd', 'licenses/Manrope-OFL.txt', 'licenses/Unbounded-OFL.txt')
    if ($entries.Count -ne $expected.Count -or @($entries | Where-Object { $_ -notin $expected }).Count -ne 0) {
        throw "Unexpected ZIP contents: $($entries -join ', ')"
    }
} finally { $archive.Dispose() }
Write-Output 'PASS: ZIP contains only the app, launcher, short guide and font licenses'

$tempBase = [IO.Path]::GetTempPath()
$checkRoot = Join-Path $tempBase ('AppleMusicRPC-package-check-' + [guid]::NewGuid().ToString('N'))
$standalone = Join-Path $checkRoot ('Standalone app ' + [char]0x266B)
$extracted = Join-Path $checkRoot 'Extracted app with spaces'
$environmentNames = @('DOTNET_ROOT', 'DOTNET_ROOT_X64', 'DOTNET_ROOT_X86', 'DOTNET_MULTILEVEL_LOOKUP', 'PATH')
$savedEnvironment = @{}
foreach ($name in $environmentNames) { $savedEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }

function Assert-Screenshot([string]$directory) {
    $path = Join-Path $directory 'artifacts\app-screenshot-overview.png'
    if (-not (Test-Path -LiteralPath $path)) { throw "App produced no window capture in $directory" }
    $picture = [Drawing.Image]::FromFile($path)
    try {
        if ($picture.Width -ne 780 -or $picture.Height -ne 560) { throw 'Unexpected app window dimensions' }
    } finally { $picture.Dispose() }
}

try {
    New-Item -ItemType Directory -Path $standalone, $extracted -Force | Out-Null
    Copy-Item -LiteralPath $exePath -Destination (Join-Path $standalone 'AppleMusicRPC.exe')
    [IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $extracted)
    if ((Get-FileHash -LiteralPath (Join-Path $extracted 'AppleMusicRPC.exe')).Hash -ne (Get-FileHash -LiteralPath $exePath).Hash) {
        throw 'ZIP and standalone EXEs differ'
    }
    # Prevent the test from finding the development SDK via PATH or DOTNET_ROOT.
    $absentRuntime = Join-Path $checkRoot 'no-runtime-installed-here'
    $env:DOTNET_ROOT = $absentRuntime
    $env:DOTNET_ROOT_X64 = $absentRuntime
    $env:DOTNET_ROOT_X86 = $absentRuntime
    $env:DOTNET_MULTILEVEL_LOOKUP = '0'
    $env:PATH = "$env:SystemRoot\System32;$env:SystemRoot"

    $app = Start-Process -FilePath (Join-Path $standalone 'AppleMusicRPC.exe') -ArgumentList @('--smoke-test', '--page=overview') -WorkingDirectory $standalone -PassThru
    if (-not $app.WaitForExit(30000)) { $app.Kill(); throw 'Standalone EXE timed out' }
    if ($app.ExitCode -ne 0) { throw "Standalone EXE failed: $($app.ExitCode)" }
    Assert-Screenshot $standalone
    Write-Output 'PASS: standalone EXE starts alone from a path with spaces and Unicode'

    $launcher = Join-Path $extracted 'Start.cmd'
    $arguments = '/d /s /c ""{0}" --smoke-test --page=overview"' -f $launcher
    $shellProcess = Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\cmd.exe') -ArgumentList $arguments -WorkingDirectory $extracted -WindowStyle Hidden -PassThru
    if (-not $shellProcess.WaitForExit(10000)) { $shellProcess.Kill(); throw 'ZIP launcher timed out' }
    if ($shellProcess.ExitCode -ne 0) { throw 'ZIP launcher failed' }
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    $screenshot = Join-Path $extracted 'artifacts\app-screenshot-overview.png'
    do {
        Start-Sleep -Milliseconds 200
        $running = @(Get-Process AppleMusicRPC -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $extracted 'AppleMusicRPC.exe') })
        if ((Test-Path -LiteralPath $screenshot) -and $running.Count -eq 0) { break }
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($running.Count -gt 0) { throw 'ZIP app did not exit after its window check' }
    Assert-Screenshot $extracted
    Write-Output 'PASS: extracted ZIP launches through Start.cmd from a path with spaces'
} finally {
    foreach ($name in $environmentNames) { [Environment]::SetEnvironmentVariable($name, $savedEnvironment[$name], 'Process') }
    if (Test-Path -LiteralPath $checkRoot) {
        $resolvedRoot = (Resolve-Path -LiteralPath $checkRoot).Path
        $resolvedTemp = (Resolve-Path -LiteralPath $tempBase).Path.TrimEnd('\') + '\'
        if (-not $resolvedRoot.StartsWith($resolvedTemp, [StringComparison]::OrdinalIgnoreCase) -or
            (Split-Path $resolvedRoot -Leaf) -notlike 'AppleMusicRPC-package-check-*') { throw 'Unsafe test cleanup path' }
        Get-Process AppleMusicRPC -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($resolvedRoot + '\', [StringComparison]::OrdinalIgnoreCase) } | Stop-Process
        Remove-Item -LiteralPath $resolvedRoot -Recurse -Force
    }
}
Write-Output 'Package checks passed. Ready to upload to GitHub Releases.'
