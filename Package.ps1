param(
    [string]$OutputPath = ''
)
$ErrorActionPreference = 'Stop'
$version = '2.3.0'
if (-not $OutputPath) { $OutputPath = Join-Path $PSScriptRoot "release\v$version" }
if (-not [IO.Path]::IsPathRooted($OutputPath)) { $OutputPath = Join-Path $PSScriptRoot $OutputPath }
$destination = [IO.Path]::GetFullPath($OutputPath)
$installer = Join-Path $PSScriptRoot 'Installer.exe'
$trainer = Join-Path $PSScriptRoot 'DawnOfManTrainer.dll'
if (-not (Test-Path -LiteralPath $installer -PathType Leaf) -or -not (Test-Path -LiteralPath $trainer -PathType Leaf)) {
    throw '请先运行 Build.ps1。'
}
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($installer).FileVersion -ne "$version.0") {
    throw "安装器版本与打包版本 v$version 不一致，请重新构建。"
}
Add-Type -Path (Join-Path $PSScriptRoot 'Mono.Cecil.dll')
$library = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($trainer)
try {
    $declared = $library.MainModule.GetType('DawnTrainer.Trainer').Fields | Where-Object Name -eq 'Version'
    if ($declared.Constant -ne $version) { throw "功能库版本与打包版本 v$version 不一致，请重新构建。" }
} finally { $library.Dispose() }
$payload = @{
    'DawnOfManTrainer.dll' = 'DawnOfManTrainer.dll'
    'Guide.txt' = '使用说明.txt'
    'Guide.en.txt' = 'Guide.en.txt'
    'Mono.Cecil.dll' = 'Mono.Cecil.dll'
    'License.txt' = 'Mono.Cecil.LICENSE.txt'
}
$bundle = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($installer)
try {
    foreach ($name in $payload.Keys) {
        $embedded = $bundle.MainModule.Resources | Where-Object Name -eq ('DawnTrainer.Bundle.' + $name)
        if (-not $embedded) { throw "安装器缺少内嵌文件 $name，请重新构建。" }
        $stream = $embedded.GetResourceStream()
        try { $actual = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
        finally { $stream.Dispose() }
        $expected = (Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $payload[$name]) -Algorithm SHA256).Hash
        if ($actual -ne $expected) { throw "内嵌文件 $name 与当前文件不一致，请重新构建。" }
    }
} finally { $bundle.Dispose() }
New-Item -ItemType Directory -Path $destination -Force | Out-Null
$releaseFiles = @(
    @{ Source = 'Installer.exe'; Name = '人类黎明修改器安装器.exe' },
    @{ Source = 'Guide.en.txt'; Name = 'Guide.en.txt' },
    @{ Source = '使用说明.txt'; Name = '使用说明.txt' },
    @{ Source = 'docs\地形资源容错修复说明.txt'; Name = '地形资源容错修复说明.txt' },
    @{ Source = 'docs\更新兼容与单项提示.txt'; Name = '更新兼容与单项提示.txt' },
    @{ Source = 'Mono.Cecil.LICENSE.txt'; Name = 'Mono.Cecil.LICENSE.txt' }
)
$publishPaths = @()
foreach ($item in $releaseFiles) {
    $source = Join-Path $PSScriptRoot $item.Source
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw ('缺少文件，请先运行 Build.ps1：' + $item.Source) }
    $published = Join-Path $destination $item.Name
    Copy-Item -LiteralPath $source -Destination $published -Force
    $publishPaths += $published
}
$archive = Join-Path $destination "DawnOfManTrainer-v$version.zip"
Compress-Archive -LiteralPath $publishPaths -DestinationPath $archive -Force
$digest = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath (Join-Path $destination 'SHA256SUMS.txt') -Encoding Ascii -Value ($digest + '  ' + [IO.Path]::GetFileName($archive))
Write-Output ('安装器与说明已打包至：' + $destination)
