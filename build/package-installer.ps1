[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$Version,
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

function ConvertTo-VersionParts {
    param([string]$InputVersion)

    if ([string]::IsNullOrWhiteSpace($InputVersion)) {
        throw "Version is required."
    }

    $numericCore = (($InputVersion -split "\+", 2)[0] -split "-", 2)[0]
    $parts = $numericCore -split "\."
    if ($parts.Count -lt 1 -or $parts.Count -gt 4) {
        throw "Version '$InputVersion' must start with 1 to 4 numeric dot-separated components."
    }

    $numbers = @()
    foreach ($part in $parts) {
        if ($part -notmatch "^\d+$") {
            throw "Version '$InputVersion' must start with numeric dot-separated components."
        }

        $number = [int]$part
        if ($number -lt 0 -or $number -gt 65535) {
            throw "Version component '$part' is outside the supported Windows file version range 0-65535."
        }

        $numbers += $number
    }

    return $numbers
}

function ConvertTo-WindowsVersion {
    param([string]$InputVersion)

    $numbers = @(ConvertTo-VersionParts -InputVersion $InputVersion)
    while ($numbers.Count -lt 4) {
        $numbers += 0
    }

    return ($numbers -join ".")
}

function Get-ProjectVersion {
    param([string]$ProjectFilePath)

    if (-not (Test-Path -LiteralPath $ProjectFilePath -PathType Leaf)) {
        return "1.0.0"
    }

    [xml]$projectXml = Get-Content -LiteralPath $ProjectFilePath -Raw
    foreach ($propertyGroup in $projectXml.Project.PropertyGroup) {
        if (-not [string]::IsNullOrWhiteSpace($propertyGroup.Version)) {
            return $propertyGroup.Version.Trim()
        }
    }

    return "1.0.0"
}

function Get-NextPatchVersion {
    param(
        [string]$BaseVersion,
        [string]$ExistingInstallerDirectory
    )

    $baseParts = @(ConvertTo-VersionParts -InputVersion $BaseVersion)
    while ($baseParts.Count -lt 3) {
        $baseParts += 0
    }

    $major = $baseParts[0]
    $minor = $baseParts[1]
    $highestPatch = $baseParts[2]

    if (Test-Path -LiteralPath $ExistingInstallerDirectory -PathType Container) {
        Get-ChildItem -LiteralPath $ExistingInstallerDirectory -Filter "UniversalClipboard-Setup-*.exe" -File |
            ForEach-Object {
                $candidateVersion = $_.BaseName.Substring("UniversalClipboard-Setup-".Length)
                if ($candidateVersion -match "^\d+\.\d+\.\d+(?:\.\d+)?$") {
                    $candidateParts = @(ConvertTo-VersionParts -InputVersion $candidateVersion)
                    if (($candidateParts.Count -ge 3) `
                        -and ($candidateParts[0] -eq $major) `
                        -and ($candidateParts[1] -eq $minor) `
                        -and ($candidateParts[2] -gt $highestPatch)) {
                        $highestPatch = $candidateParts[2]
                    }
                }
            }
    }

    $nextPatch = $highestPatch + 1
    if ($nextPatch -gt 65535) {
        throw "Next patch version '$nextPatch' is outside the supported Windows file version range 0-65535."
    }

    return "$major.$minor.$nextPatch"
}

function Resolve-PackageVersion {
    param(
        [string]$RequestedVersion,
        [bool]$WasRequested
    )

    if ($WasRequested) {
        if ([string]::IsNullOrWhiteSpace($RequestedVersion)) {
            throw "Version is required when -Version is specified."
        }

        return $RequestedVersion.Trim()
    }

    $baseVersion = Get-ProjectVersion -ProjectFilePath $projectPath
    $nextVersion = Get-NextPatchVersion `
        -BaseVersion $baseVersion `
        -ExistingInstallerDirectory $installerDir
    Write-Host "No -Version supplied; auto-selected next build version $nextVersion."
    return $nextVersion
}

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

$Version = Resolve-PackageVersion `
    -RequestedVersion $Version `
    -WasRequested $PSBoundParameters.ContainsKey("Version")
$windowsVersion = ConvertTo-WindowsVersion -InputVersion $Version
$installerPath = Join-Path $installerDir "UniversalClipboard-Setup-$Version.exe"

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
    "-p:Version=$Version",
    "-p:AssemblyVersion=$windowsVersion",
    "-p:FileVersion=$windowsVersion",
    "-p:InformationalVersion=$Version",
    "-p:IncludeSourceRevisionInInformationalVersion=false",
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
    "/DVersionInfoVersion=$windowsVersion",
    "/DSourceDir=$publishDir",
    "/DOutputDir=$installerDir",
    $installerScriptPath)

if (-not (Test-Path -LiteralPath $installerPath -PathType Leaf)) {
    throw "Installer build completed but '$installerPath' was not created."
}

Get-Item -LiteralPath $installerPath |
    Select-Object FullName, @{Name = "SizeMB"; Expression = { [math]::Round($_.Length / 1MB, 2) }}, LastWriteTime
