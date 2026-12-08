# Load build dependencies from libs\
Get-ChildItem "libs\*.dll" | ForEach-Object {
    [System.Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null
}

$dll = Resolve-Path "bin\Release\DataverseAI.TextToSolution.dll" -ErrorAction SilentlyContinue
if (-not $dll -or -not (Test-Path $dll)) {
    $dll = Resolve-Path "bin\Debug\DataverseAI.TextToSolution.dll"
}
[System.Reflection.Assembly]::LoadFrom($dll) | Out-Null

# Locate optional XrmToolBox install folder so UI tests can instantiate PluginControlBase cleanly
$xrmDirs = @()
if ($env:XRMTOOLBOX_PATH -and (Test-Path $env:XRMTOOLBOX_PATH)) { $xrmDirs += $env:XRMTOOLBOX_PATH }
foreach ($p in @((Join-Path $env:LOCALAPPDATA "XrmToolBox"), "C:\XrmToolBox")) {
    if (Test-Path $p) { $xrmDirs += $p }
}
if ($xrmDirs.Count -eq 0) {
    $foundExe = Get-ChildItem -Path (Join-Path $env:USERPROFILE "Desktop") -Filter "XrmToolBox.exe" -Recurse -Depth 3 -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($foundExe) { $xrmDirs += $foundExe.DirectoryName }
}
[DataverseAI.TextToSolution.Tests.UiAndEdgeCaseTests]::RegisterHostAssemblyDirs([string[]]$xrmDirs)

$action = [Action[string]]{
    param($text)
    Write-Host $text
}

$diffFailed = 0
try {
    [DataverseAI.TextToSolution.Tests.DiffEngineTests]::RunAllTests($action)
} catch {
    $diffFailed = 1
    Write-Error $_.Exception.Message
}

Write-Host ""
$xmlFailed = [DataverseAI.TextToSolution.Tests.XmlPatcherTests]::RunAllTests()

Write-Host ""
$uiFailed = [DataverseAI.TextToSolution.Tests.UiAndEdgeCaseTests]::RunAllTests()

if ($diffFailed -ne 0 -or $xmlFailed -ne 0 -or $uiFailed -ne 0) {
    Write-Error "Tests failed! (Diff=$diffFailed, Xml=$xmlFailed, UiAndEdge=$uiFailed)"
    exit 1
} else {
    Write-Host "`nAll test suites passed successfully!" -ForegroundColor Green
}
