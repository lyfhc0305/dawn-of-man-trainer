param([string]$GamePath = '..\DawnOfMan', [string]$WorkshopOutput = '')
$ErrorActionPreference = 'Stop'
if ([IO.Path]::IsPathRooted($GamePath) -and [IO.Path]::GetPathRoot($GamePath).Length -lt 3) { throw '请使用相对脚本的路径，或包含完整根目录的绝对路径。' }
if (-not [IO.Path]::IsPathRooted($GamePath)) { $GamePath = Join-Path $PSScriptRoot $GamePath }
$GamePath = [IO.Path]::GetFullPath($GamePath)
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$managedPath = Join-Path $GamePath 'DawnOfMan_Data\Managed'
$references = @('mscorlib','System','System.Core','netstandard','Assembly-CSharp','UnityEngine','UnityEngine.CoreModule','UnityEngine.IMGUIModule','UnityEngine.InputLegacyModule','UnityEngine.PhysicsModule','UnityEngine.TextRenderingModule','UnityEngine.ImageConversionModule') | ForEach-Object { '/reference:' + (Join-Path $managedPath ($PSItem + '.dll')) }
$sourceFiles = @('Trainer.cs','Lang.cs','TrainerPolicy.cs','TrainerView.cs','TrainerUi.cs','TrainerData.cs','TerrainData.cs','TrainerTerrain.cs','TrainerFeatures.cs','TrainerFeatureView.cs','TrainerMultipliers.cs','IntegrationChecks.cs','IntegrationFeatureChecks.cs','IntegrationMultiplierChecks.cs','IntegrationTerrainChecks.cs') | ForEach-Object { Join-Path (Join-Path $PSScriptRoot 'src') $PSItem }
if ($WorkshopOutput) {
    $references += '/reference:' + (Join-Path $managedPath 'Assembly-CSharp-firstpass.dll')
    $sourceFiles += Join-Path $PSScriptRoot 'workshop\Subscription.cs'
    & $compilerPath /nologo /noconfig /target:library /optimize+ /nostdlib+ /codepage:65001 /define:WORKSHOP ('/out:' + $WorkshopOutput) $references $sourceFiles
    if ($LASTEXITCODE -ne 0) { throw '工坊功能库编译失败' }
    return
}
& $compilerPath /nologo /noconfig /target:library /optimize+ /nostdlib+ /codepage:65001 ('/out:' + (Join-Path $PSScriptRoot 'DawnOfManTrainer.dll')) $references $sourceFiles
if ($LASTEXITCODE -ne 0) { throw '修改器编译失败' }
$installerSources = @('SetupText.cs','Installer.cs','InstallerCompatibility.cs','InstallerHost.cs','GameDiscovery.cs','InstallerWindow.cs') | ForEach-Object { Join-Path (Join-Path $PSScriptRoot 'src') $PSItem }
$installerResources = @{
    'Mono.Cecil.dll' = 'Mono.Cecil.dll'
    'DawnOfManTrainer.dll' = 'DawnOfManTrainer.dll'
    '使用说明.txt' = 'Guide.txt'
    'Guide.en.txt' = 'Guide.en.txt'
    'Mono.Cecil.LICENSE.txt' = 'License.txt'
}.GetEnumerator() | ForEach-Object { '/resource:' + (Join-Path $PSScriptRoot $PSItem.Key) + ',DawnTrainer.Bundle.' + $PSItem.Value }
& $compilerPath /nologo /target:winexe /main:InstallerHost /optimize+ /codepage:65001 /reference:System.Windows.Forms.dll /reference:System.Drawing.dll ('/win32manifest:' + (Join-Path $PSScriptRoot 'src\Installer.manifest')) ('/reference:' + (Join-Path $PSScriptRoot 'Mono.Cecil.dll')) ('/out:' + (Join-Path $PSScriptRoot 'Installer.exe')) $installerResources $installerSources
if ($LASTEXITCODE -ne 0) { throw '安装器编译失败' }
Write-Host '构建完成。'
