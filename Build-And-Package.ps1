<#
.SYNOPSIS
    Builds, locally deploys, and packages the Text-to-Solution AI tool for XrmToolBox.
#>

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "  Building Text-to-Solution AI for XrmToolBox    " -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

$msbuild = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\msbuild.exe"
$nuget = "C:\Users\y.barka\AppData\Local\Microsoft\PowerAppsCLI\nuget.exe"

# 1. Build
Write-Host "`n[1/3] Building solution in Release mode..." -ForegroundColor Yellow
& $msbuild DataverseAI.TextToSolution.csproj /p:Configuration=Release /v:m
if ($LASTEXITCODE -ne 0) {
    Write-Error "Build failed with exit code $LASTEXITCODE"
    exit $LASTEXITCODE
}
Write-Host "  -> Build succeeded! DLL generated at bin\Release\DataverseAI.TextToSolution.dll" -ForegroundColor Green

# 2. Local Deployment to XrmToolBox
Write-Host "`n[2/3] Deploying to local XrmToolBox Plugins directory..." -ForegroundColor Yellow

# Close XrmToolBox if running so Windows unlocks the DLL
$xtbProcesses = Get-Process XrmToolBox -ErrorAction SilentlyContinue
if ($xtbProcesses) {
    Write-Host "  -> Closing active XrmToolBox instance to release file lock..." -ForegroundColor Yellow
    Stop-Process -Name XrmToolBox -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
}

$pluginsDir = "$env:APPDATA\MscrmTools\XrmToolBox\Plugins"
$toolSubDir = Join-Path $pluginsDir "DataverseAI.TextToSolution"

New-Item -ItemType Directory -Force -Path $toolSubDir | Out-Null
Copy-Item "bin\Release\DataverseAI.TextToSolution.dll" "$toolSubDir\" -Force
Copy-Item "bin\Release\DataverseAI.TextToSolution.pdb" "$toolSubDir\" -Force
Copy-Item "bin\Release\Newtonsoft.Json.dll" "$toolSubDir\" -Force
Copy-Item "bin\Release\DataverseAI.TextToSolution.dll" "$pluginsDir\" -Force

Write-Host "  -> Successfully deployed updated DLL to: $toolSubDir" -ForegroundColor Green

# 3. Package NuGet (.nupkg)
Write-Host "`n[3/3] Generating NuGet package (.nupkg) for XrmToolBox Tool Library..." -ForegroundColor Yellow
$nupkgDir = "nupkg"
New-Item -ItemType Directory -Force -Path $nupkgDir | Out-Null

& $nuget pack DataverseAI.TextToSolution.nuspec -OutputDirectory $nupkgDir
if ($LASTEXITCODE -ne 0) {
    Write-Error "NuGet packing failed with exit code $LASTEXITCODE"
    exit $LASTEXITCODE
}

$package = Get-ChildItem "$nupkgDir\*.nupkg" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
Write-Host "  -> Package created: $($package.FullName)" -ForegroundColor Green

Write-Host "`n==================================================" -ForegroundColor Cyan
Write-Host "  ALL DONE!                                      " -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "XrmToolBox plugin is now updated!" -ForegroundColor Green
Write-Host "You can now open XrmToolBox and run your deployment." -ForegroundColor Green
Write-Host "`nTo publish to XrmToolBox Tool Library (NuGet.org):" -ForegroundColor White
Write-Host "  Run:" -ForegroundColor Gray
Write-Host "  $nuget push $($package.FullName) -ApiKey YOUR_NUGET_KEY -Source https://api.nuget.org/v3/index.json" -ForegroundColor Yellow
Write-Host "==================================================" -ForegroundColor Cyan
