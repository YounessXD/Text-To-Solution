<#
.SYNOPSIS
    Builds, verifies version alignment, locally deploys, and packages Text-to-Solution AI for XrmToolBox.
#>

param(
    [switch]$SkipLocalDeploy
)

$ErrorActionPreference = "Stop"

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "  Building Text-to-Solution AI for XrmToolBox    " -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

# Locate MSBuild dynamically
$msbuildCandidates = @(
    "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\msbuild.exe",
    "C:\Windows\Microsoft.NET\Framework\v4.0.30319\msbuild.exe"
)
$msbuild = $msbuildCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $msbuild) {
    $msbuildCmd = Get-Command msbuild.exe -ErrorAction SilentlyContinue
    if ($msbuildCmd) { $msbuild = $msbuildCmd.Source }
}
if (-not $msbuild) {
    Write-Error "Could not locate msbuild.exe. Please install .NET Framework / Visual Studio Build Tools."
    exit 1
}

# Locate nuget.exe dynamically
$nugetCmd = Get-Command nuget.exe -ErrorAction SilentlyContinue
$nugetCandidates = @(
    $(if ($nugetCmd) { $nugetCmd.Source } else { $null }),
    (Join-Path $env:LOCALAPPDATA "Microsoft\PowerAppsCLI\nuget.exe"),
    (Join-Path $PSScriptRoot "nuget.exe")
) | Where-Object { $_ -and (Test-Path $_) }
$nuget = $nugetCandidates | Select-Object -First 1
if (-not $nuget) {
    Write-Error "Could not locate nuget.exe. Install nuget.exe in PATH or place it alongside this script."
    exit 1
}

# 0. Verify AssemblyVersion / AssemblyFileVersion match .nuspec <version> (XrmToolBox requirement)
$asmInfoText = Get-Content "Properties\AssemblyInfo.cs" -Raw
$asmVerMatch = [regex]::Match($asmInfoText, 'AssemblyFileVersion\("([^"]+)"\)')
[xml]$nuspecXml = Get-Content "DataverseAI.TextToSolution.nuspec"
$nuspecVer = $nuspecXml.package.metadata.version

if (-not $asmVerMatch.Success -or $asmVerMatch.Groups[1].Value -ne $nuspecVer) {
    Write-Error "Version mismatch! AssemblyFileVersion ($($asmVerMatch.Groups[1].Value)) MUST match DataverseAI.TextToSolution.nuspec <version> ($nuspecVer)."
    exit 1
}
Write-Host "  -> Version alignment verified: $nuspecVer" -ForegroundColor Green

# 1. Build
Write-Host "`n[1/3] Building solution in Release mode..." -ForegroundColor Yellow
& $msbuild DataverseAI.TextToSolution.csproj /p:Configuration=Release /v:m
if ($LASTEXITCODE -ne 0) {
    Write-Error "Build failed with exit code $LASTEXITCODE"
    exit $LASTEXITCODE
}
Write-Host "  -> Build succeeded! DLL generated at bin\Release\DataverseAI.TextToSolution.dll" -ForegroundColor Green

# 2. Local Deployment to XrmToolBox
if (-not $SkipLocalDeploy) {
    Write-Host "`n[2/3] Deploying to local XrmToolBox Plugins directory..." -ForegroundColor Yellow

    $xtbProcesses = Get-Process XrmToolBox -ErrorAction SilentlyContinue
    if ($xtbProcesses) {
        Write-Host "  -> Closing active XrmToolBox instance to release file lock..." -ForegroundColor Yellow
        Stop-Process -Name XrmToolBox -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 2
    }

    $pluginsDir = Join-Path $env:APPDATA "MscrmTools\XrmToolBox\Plugins"
    New-Item -ItemType Directory -Force -Path $pluginsDir | Out-Null
    Copy-Item "bin\Release\DataverseAI.TextToSolution.dll" "$pluginsDir\" -Force

    # Remove any stale subfolder copy to mirror the exact NuGet Tool Library installation layout
    $legacySubDir = Join-Path $pluginsDir "DataverseAI.TextToSolution"
    if (Test-Path $legacySubDir) {
        Remove-Item $legacySubDir -Recurse -Force -ErrorAction SilentlyContinue
    }

    Write-Host "  -> Successfully deployed updated DLL to: $pluginsDir\DataverseAI.TextToSolution.dll" -ForegroundColor Green
}

# 3. Package NuGet (.nupkg)
Write-Host "`n[3/3] Generating NuGet package (.nupkg) for XrmToolBox Tool Library..." -ForegroundColor Yellow
$nupkgDir = "nupkg"
New-Item -ItemType Directory -Force -Path $nupkgDir | Out-Null

& $nuget pack DataverseAI.TextToSolution.nuspec -OutputDirectory $nupkgDir -NoPackageAnalysis
if ($LASTEXITCODE -ne 0) {
    Write-Error "NuGet packing failed with exit code $LASTEXITCODE"
    exit $LASTEXITCODE
}

$package = Get-ChildItem "$nupkgDir\DataverseAI.TextToSolution.$nuspecVer.nupkg" -ErrorAction SilentlyContinue
if (-not $package) {
    $package = Get-ChildItem "$nupkgDir\*.nupkg" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
}

# Upgrade packaged nuspec metadata inside .nupkg to modern NuGet.org tags (<icon> + <readme>)
# (Older local nuget.exe 5.2 rejects <icon>/<readme> during local pack even though images/icon.png & README.md are packed)
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($package.FullName, [System.IO.Compression.ZipArchiveMode]::Update)
try {
    $nuspecEntry = $zip.GetEntry("DataverseAI.TextToSolution.nuspec")
    if ($nuspecEntry) {
        $sr = New-Object System.IO.StreamReader($nuspecEntry.Open(), [System.Text.Encoding]::UTF8)
        $nuspecContent = $sr.ReadToEnd()
        $sr.Dispose()

        $nuspecContent = [regex]::Replace(
            $nuspecContent,
            '<iconUrl>[^<]*</iconUrl>',
            "<icon>images/icon.png</icon>`r`n    <readme>README.md</readme>"
        )

        $nuspecEntry.Delete()
        $newEntry = $zip.CreateEntry("DataverseAI.TextToSolution.nuspec", [System.IO.Compression.CompressionLevel]::Optimal)
        $sw = New-Object System.IO.StreamWriter($newEntry.Open(), (New-Object System.Text.UTF8Encoding($false)))
        $sw.Write($nuspecContent)
        $sw.Dispose()
    }
}
finally {
    $zip.Dispose()
}

Write-Host "  -> Package created (with embedded <icon> & <readme>): $($package.FullName)" -ForegroundColor Green

Write-Host "`n==================================================" -ForegroundColor Cyan
Write-Host "  ALL DONE! (v$nuspecVer)" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "To publish to NuGet.org & the XrmToolBox Tool Library:" -ForegroundColor White
Write-Host "  nuget push `"$($package.FullName)`" -ApiKey YOUR_NUGET_API_KEY -Source https://api.nuget.org/v3/index.json" -ForegroundColor Yellow
Write-Host "==================================================" -ForegroundColor Cyan
