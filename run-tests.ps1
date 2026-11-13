Get-ChildItem "libs\*.dll" | ForEach-Object {
    [System.Reflection.Assembly]::LoadFrom($_.FullName) | Out-Null
}

$dll = Resolve-Path "bin\Release\DataverseAI.TextToSolution.dll" -ErrorAction SilentlyContinue
if (-not $dll -or -not (Test-Path $dll)) {
    $dll = Resolve-Path "bin\Debug\DataverseAI.TextToSolution.dll"
}
[System.Reflection.Assembly]::LoadFrom($dll) | Out-Null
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

if ($diffFailed -ne 0 -or $xmlFailed -ne 0) {
    Write-Error "Tests failed!"
    exit 1
} else {
    Write-Host "`nAll test suites passed successfully!" -ForegroundColor Green
}
