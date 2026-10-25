param([string]$GamePath = '..\DawnOfMan')
$ErrorActionPreference = 'Stop'
if (-not [IO.Path]::IsPathRooted($GamePath)) { $GamePath=Join-Path $PSScriptRoot $GamePath }
$taskRoot = Join-Path $PSScriptRoot ('work\compatibility-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $taskRoot -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Mono.Cecil.dll') -Destination $taskRoot
$taskOriginal = Join-Path $GamePath 'DawnTrainer\Assembly-CSharp.dll.original'
if (-not (Test-Path -LiteralPath $taskOriginal)) { $taskOriginal = Join-Path $GamePath 'DawnOfMan_Data\Managed\Assembly-CSharp.dll' }
$taskCompiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$taskRunner = Join-Path $taskRoot 'ForwardCompatibilityChecks.exe'
& $taskCompiler /nologo /target:exe /codepage:65001 /main:ForwardCompatibilityChecks ('/reference:' + (Join-Path $PSScriptRoot 'Mono.Cecil.dll')) ('/out:'+$taskRunner) (Join-Path $PSScriptRoot 'src\Installer.cs') (Join-Path $PSScriptRoot 'src\InstallerCompatibility.cs') (Join-Path $PSScriptRoot 'tests\ForwardCompatibilityChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Compatibility runner compilation failed' }
& $taskRunner $taskOriginal $PSScriptRoot (Join-Path $taskRoot 'games')
if ($LASTEXITCODE -ne 0) { throw 'Forward compatibility checks failed' }
