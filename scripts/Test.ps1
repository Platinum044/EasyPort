[CmdletBinding()]
param([switch]$NoRestore)

$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $project = '.\src\EasyPort\EasyPort.csproj'
    if (-not $NoRestore) {
        dotnet restore $project --locked-mode
        if ($LASTEXITCODE) { throw 'Dependency restore failed.' }
    }

    # Exercise the published layout. A build can have EasyPort.pri even when publish omits it.
    $outputDir = '.\artifacts\mock-publish'
    $index = Join-Path $outputDir 'EasyPort.pri'
    if (Test-Path -LiteralPath $index -PathType Leaf) { Remove-Item -LiteralPath $index }
    dotnet publish $project -c Mock --no-restore -o $outputDir
    if ($LASTEXITCODE) { throw 'Mock publish failed.' }
    if (-not (Test-Path -LiteralPath $index -PathType Leaf)) { throw 'Missing published EasyPort.pri.' }

    $exe = Join-Path $outputDir 'EasyPort.exe'
    & $exe | Tee-Object -Variable output | Out-Host
    if ($LASTEXITCODE -or $output -notcontains 'UI TEST PASS') { throw 'Mock tests failed.' }
} finally {
    Pop-Location
}
