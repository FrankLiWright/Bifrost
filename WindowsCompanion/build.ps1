[CmdletBinding()]
param(
    [switch]$FrameworkDependent
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'BifrostReceiver\BifrostReceiver.csproj'
$readme = Join-Path $root 'README.md'
$output = Join-Path $root 'dist'

if (-not (Test-Path -LiteralPath $project)) {
    throw "Receiver project not found: $project"
}

if (Test-Path -LiteralPath $output) {
    $resolvedOutput = (Resolve-Path -LiteralPath $output).Path
    $expected = [System.IO.Path]::GetFullPath($output)
    if ($resolvedOutput -ne $expected) {
        throw "Unexpected dist path, refusing to delete: $resolvedOutput"
    }

    Remove-Item -LiteralPath $resolvedOutput -Recurse -Force
}

$selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }

$publishArguments = @(
    'publish',
    $project,
    '-c', 'Release',
    '-r', 'win-x64',
    '--self-contained', $selfContained,
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-o', $output,
    '--nologo'
)

& dotnet @publishArguments
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed (exit code $LASTEXITCODE)"
}

if (Test-Path -LiteralPath $readme) {
    Copy-Item -LiteralPath $readme -Destination (Join-Path $output 'README.md') -Force
}

$docs = Join-Path $root 'docs'
if (Test-Path -LiteralPath $docs) {
    Copy-Item -LiteralPath $docs -Destination (Join-Path $output 'docs') -Recurse -Force
}

Write-Host ""
Write-Host "Published to: $output"
Get-ChildItem -LiteralPath $output | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
