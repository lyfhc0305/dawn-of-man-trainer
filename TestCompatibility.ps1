param(
    [string]$GamePath = '..\DawnOfMan',
    [string]$WorkPath = (Join-Path $PSScriptRoot ('work\compatibility-' + [Guid]::NewGuid().ToString('N'))),
    [switch]$CheckTerrainRoundTrip
)
$ErrorActionPreference = 'Stop'
if (-not [IO.Path]::IsPathRooted($GamePath)) { $GamePath=Join-Path $PSScriptRoot $GamePath }
$taskRoot = [IO.Path]::GetFullPath($WorkPath)
if (Test-Path -LiteralPath $taskRoot) { throw 'Compatibility checks require a new test directory.' }
New-Item -ItemType Directory -Path $taskRoot | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Mono.Cecil.dll') -Destination $taskRoot
$taskOriginal = Join-Path $GamePath 'DawnTrainer\Assembly-CSharp.dll.original'
if (-not (Test-Path -LiteralPath $taskOriginal)) { $taskOriginal = Join-Path $GamePath 'DawnOfMan_Data\Managed\Assembly-CSharp.dll' }
$taskCompiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$taskRunner = Join-Path $taskRoot 'ForwardCompatibilityChecks.exe'
& $taskCompiler /nologo /target:exe /codepage:65001 /main:ForwardCompatibilityChecks ('/reference:' + (Join-Path $PSScriptRoot 'Mono.Cecil.dll')) ('/out:'+$taskRunner) (Join-Path $PSScriptRoot 'src\SetupText.cs') (Join-Path $PSScriptRoot 'src\Installer.cs') (Join-Path $PSScriptRoot 'src\InstallerCompatibility.cs') (Join-Path $PSScriptRoot 'tests\ForwardCompatibilityChecks.cs')
if ($LASTEXITCODE -ne 0) { throw 'Compatibility runner compilation failed' }
& $taskRunner $taskOriginal $PSScriptRoot (Join-Path $taskRoot 'games')
if ($LASTEXITCODE -ne 0) { throw 'Forward compatibility checks failed' }
if ($CheckTerrainRoundTrip) {
    $check = Join-Path $taskRoot 'TerrainRoundTripChecks.exe'
    & $taskCompiler /nologo /target:exe /codepage:65001 ('/out:'+$check) (Join-Path $PSScriptRoot 'tests\TerrainRoundTripChecks.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Terrain XML runner compilation failed' }
    $config = Join-Path $taskRoot 'test.runtimeconfig.json'
    Set-Content -LiteralPath $config -Encoding Ascii -Value '{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}'
    foreach ($case in @('diagnostic','placement','catalog','private-amount','terrain-field')) {
        $managed = Join-Path $taskRoot "games\$case\DawnOfMan_Data\Managed"
        Copy-Item -LiteralPath $check -Destination $managed
        Push-Location -LiteralPath $managed
        try {
            & dotnet exec --runtimeconfig $config .\TerrainRoundTripChecks.exe "$taskRoot\$case-input.xml" "$taskRoot\$case-output.xml" $case
            if ($LASTEXITCODE -ne 0) { throw "Terrain XML round trip failed for $case" }
        } finally { Pop-Location }
    }
}
