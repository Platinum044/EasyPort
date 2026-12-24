#requires -Version 7.2
[CmdletBinding()]
param(
    [string]$MakeNSIS = 'makensis.exe',
    [string]$Revision,
    [switch]$TestExtract
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/EasyPort/EasyPort.csproj'
$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup[0].Version
$stage = Join-Path $root ('artifacts/setup/' + [guid]::NewGuid().ToString('N'))
$payload = Join-Path $stage 'payload'
$notices = Join-Path $payload 'Notices'
$compiler = (Get-Command $MakeNSIS -CommandType Application).Source
$extra = @()
if ($Revision) {
    if ($Revision -notmatch '^[0-9a-f]{40}$') { throw 'Expected a full Git commit ID.' }
    $extra += "-p:SourceRevisionId=$Revision"
}

# Keep .NET and WinUI local to the app, including on Windows 10 without MSIX.
dotnet publish $project -c Release -o $payload --self-contained true @extra `
    -p:RestoreLockedMode=true -p:DisableTransitiveFrameworkReferenceDownloads=true `
    -p:DebugType=None -p:DebugSymbols=false -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE) { throw 'Publish failed.' }
foreach ($name in 'EasyPort.exe','EasyPort.ico','EasyPort.png','EasyPort.pri','coreclr.dll','Microsoft.UI.Xaml.dll','Microsoft.WindowsAppRuntime.dll') {
    $file = Join-Path $payload $name
    if (-not (Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) {
        throw "Missing or empty file in installer payload: $name"
    }
}

Copy-Item -LiteralPath "$root/LICENSE" -Destination $payload
New-Item -Path $notices -ItemType Directory | Out-Null
$assets = Get-Content "$root/src/EasyPort/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$framework = $assets.project.frameworks.Values | Select-Object -First 1
$packages = @($assets.libraries.Keys | Where-Object { $_ -match '^(Microsoft\.WindowsAppSDK\.|Microsoft\.Web\.WebView2/|System\.(Management|CodeDom)/)' })
foreach ($dep in $framework.downloadDependencies) {
    $v = $dep.version.Trim('[',']').Split(',')[0]
    if ($dep.name -eq 'Microsoft.Windows.SDK.NET.Ref') {
        "Microsoft.Windows.SDK.NET.Ref $v  https://aka.ms/WinSDKLicenseURL" | Set-Content "$notices/Windows-SDK.txt"
    } elseif ($dep.name -eq 'Microsoft.NETCore.App.Runtime.win-x64') {
        $packages += "$($dep.name)/$v"
    }
}
foreach ($package in $packages) {
    $id = $package.Split('/')[0]
    $dir = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ $package.ToLowerInvariant() } |
        Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $dir) { throw "Missing NuGet package $package" }
    foreach ($f in Get-ChildItem $dir -File -Filter '*.txt' | Where-Object Name -Match 'LICENSE|NOTICE') {
        Copy-Item $f.FullName -Destination "$notices/$id-$($f.Name)"
    }
}
Copy-Item -LiteralPath (Join-Path (Split-Path $compiler) 'COPYING') -Destination "$notices/NSIS-COPYING.txt"
$intro = @"
EasyPort $version | Windows 10 1809 or later, Windows 11 (x64)
https://github.com/Platinum044/EasyPort

EasyPort 源代码及图标遵循 MIT 许可证。安装即表示同意以下适用于微软组件的条款。
本安装包自带 .NET 与 Windows App SDK。第三方许可和声明见安装目录中的 Notices 文件夹。

EasyPort code and icons are licensed under MIT. By installing, you agree to the
Microsoft terms below as they apply to the bundled components. The installer
includes .NET and the Windows App SDK. See Notices for third-party licenses.
"@
$terms = @($intro)
foreach ($file in 'LICENSE','Notices/Microsoft.WindowsAppSDK.Runtime-license.txt',
    'Notices/Microsoft.NETCore.App.Runtime.win-x64-LICENSE.TXT','Notices/Microsoft.Web.WebView2-LICENSE.txt','Notices/Windows-SDK.txt') {
    $terms += Get-Content (Join-Path $payload $file) -Raw -Encoding utf8
}
(($terms -join "`r`n`r`n") -replace '\r?\n', "`r`n") | Set-Content "$notices/Terms.txt" -Encoding unicode

# Remove only files supplied by this build. Keep user settings and unrelated files.
$files = Get-ChildItem $payload -File -Recurse
$manifest = foreach ($f in $files) { 'Delete "$INSTDIR\' + $f.FullName.Substring($payload.Length + 1) + '"' }
$manifest += foreach ($d in Get-ChildItem $payload -Directory -Recurse | Sort-Object FullName -Descending) {
    'RMDir "$INSTDIR\' + $d.FullName.Substring($payload.Length + 1) + '"'
}
$manifest | Set-Content "$stage/remove-files.nsh" -Encoding utf8BOM
$kb = [Math]::Ceiling(($files | Measure-Object Length -Sum).Sum / 1KB)
Copy-Item "$PSScriptRoot/EasyPort.nsi" $stage
$flags = @('/V2','/INPUTCHARSET','UTF8',"/DVERSION=$version","/DSIZE_KB=$kb")
if ($TestExtract) { $flags += '/DTEST_EXTRACT' }
& $compiler @flags "$stage/EasyPort.nsi"
if ($LASTEXITCODE) { throw 'NSIS failed.' }
$name = if ($TestExtract) { 'TestSetup.exe' } else { "EasyPort-$version-Setup-x64.exe" }
$hash = (Get-FileHash "$stage/$name" -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $name`n" | Set-Content "$stage/$name.sha256" -NoNewline -Encoding ascii
Write-Output "$stage/$name"
