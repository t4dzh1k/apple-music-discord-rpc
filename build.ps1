param([switch]$Test, [switch]$Publish)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnetPath = Join-Path $PSScriptRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnetPath)) {
    $dotnetCommand = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCommand) { throw 'Install .NET 10 SDK: https://dotnet.microsoft.com/download/dotnet/10.0' }
    $dotnetPath = $dotnetCommand.Source
}
& $dotnetPath build src\AppleMusicRpc -c Release
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
if ($Test) {
    & $dotnetPath run --project tests\AppleMusicRpc.Tests -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
}
if ($Publish) {
    & $dotnetPath publish src\AppleMusicRpc -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o artifacts\portable
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    Copy-Item -LiteralPath packaging\QUICK_START.txt -Destination artifacts\portable\README.txt
    Copy-Item -LiteralPath Start.cmd -Destination artifacts\portable\Start.cmd
    Copy-Item -LiteralPath artifacts\portable\AppleMusicRPC.exe -Destination artifacts\AppleMusicRPC.exe
    # Package an explicit file list so old build output and local diagnostics never ship.
    $packageFiles = @('artifacts\portable\AppleMusicRPC.exe', 'artifacts\portable\README.txt',
        'artifacts\portable\Start.cmd', 'artifacts\portable\licenses')
    Compress-Archive -LiteralPath $packageFiles -DestinationPath artifacts\AppleMusicRPC-win-x64.zip -Force
    $checksums = foreach ($name in @('AppleMusicRPC.exe', 'AppleMusicRPC-win-x64.zip')) {
        $hash = (Get-FileHash -LiteralPath (Join-Path artifacts $name) -Algorithm SHA256).Hash.ToLowerInvariant()
        '{0}  {1}' -f $hash, $name
    }
    $checksums | Set-Content -LiteralPath artifacts\SHA256SUMS.txt -Encoding ASCII
    Write-Host 'Ready: artifacts\AppleMusicRPC.exe (download and double-click)'
    Write-Host 'Ready: artifacts\AppleMusicRPC-win-x64.zip'
}
