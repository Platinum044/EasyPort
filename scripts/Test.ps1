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

    dotnet build $project -c Mock --no-restore
    if ($LASTEXITCODE) { throw 'Mock build failed.' }

    $exe = '.\src\EasyPort\bin\Mock\net10.0-windows10.0.26100.0\win-x64\EasyPort.exe'
    & $exe | Tee-Object -Variable output | Out-Host
    if ($LASTEXITCODE -or $output -notcontains 'UI TEST PASS') { throw 'Mock tests failed.' }
} finally {
    Pop-Location
}
