[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$Version = "1.0.0",
    [string]$InnoCompilerPath,
    [switch]$SkipTests,
    [switch]$PublishOnly
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$solutionPath = Join-Path $repoRoot "UniversalClipboard.sln"
$projectPath = Join-Path $repoRoot "src\UniversalClipboard\UniversalClipboard.csproj"
$installerScriptPath = Join-Path $repoRoot "installer\UniversalClipboard.iss"
$publishDir = Join-Path $repoRoot "artifacts\publish\$Runtime"
$installerDir = Join-Path $repoRoot "artifacts\installer"
$installerPath = Join-Path $installerDir "UniversalClipboard-Setup-$Version.exe"

function Get-InnoCompiler {
    param([string]$RequestedPath)

    if (-not [string]::IsNullOrWhiteSpace($RequestedPath)) {
        if (Test-Path -LiteralPath $RequestedPath -PathType Leaf) {
            return (Resolve-Path -LiteralPath $RequestedPath).Path
        }

        throw "Inno Setup compiler was not found at '$RequestedPath'."
    }

    $fromPath = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
    if ($fromPath) {
        return $fromPath.Source
    }

    $knownPaths = @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )

    foreach ($knownPath in $knownPaths) {
        if (Test-Path -LiteralPath $knownPath -PathType Leaf) {
            return $knownPath
        }
    }

    return $null
}

function Invoke-NativeCommand {
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath,

        [Parameter(Mandatory = $true)]
        [string[]]$ArgumentList
    )

    & $FilePath @ArgumentList
    if ($LASTEXITCODE -ne 0) {
        throw "'$FilePath $($ArgumentList -join ' ')' failed with exit code $LASTEXITCODE."
    }
}

New-Item -ItemType Directory -Path $publishDir, $installerDir -Force | Out-Null

Invoke-NativeCommand "dotnet" @("restore", $solutionPath)

if (-not $SkipTests) {
    Invoke-NativeCommand "dotnet" @(
        "test",
        $solutionPath,
        "--configuration",
        $Configuration,
        "--no-restore",
        "--nologo")
}

Invoke-NativeCommand "dotnet" @(
    "publish",
    $projectPath,
    "--configuration",
    $Configuration,
    "--runtime",
    $Runtime,
    "--self-contained",
    "true",
    "-p:PublishSingleFile=true",
    "-p:EnableCompressionInSingleFile=true",
    "-p:DebugType=embedded",
    "--output",
    $publishDir)

$publishedExe = Join-Path $publishDir "UniversalClipboard.exe"
if (-not (Test-Path -LiteralPath $publishedExe -PathType Leaf)) {
    throw "Publish completed but '$publishedExe' was not created."
}

if ($PublishOnly) {
    Write-Host "Published UniversalClipboard to: $publishDir"
    return
}

$isccPath = Get-InnoCompiler -RequestedPath $InnoCompilerPath
if (-not $isccPath) {
    throw "Inno Setup compiler (ISCC.exe) was not found. Install Inno Setup 6, then rerun this script. You can also pass -InnoCompilerPath 'C:\Path\To\ISCC.exe'."
}

Invoke-NativeCommand $isccPath @(
    "/DAppVersion=$Version",
    "/DSourceDir=$publishDir",
    "/DOutputDir=$installerDir",
    $installerScriptPath)

if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
    throw "Installer build completed but '$installerPath' was not created."
}

Get-Item -LiteralPath $installerPath |
    Select-Object FullName, @{Name = "SizeMB"; Expression = { [math]::Round($_.Length / 1MB, 2) }}, LastWriteTime
