# Build a plugin from the source tree and locally installed game references.
# The only output is bin\ER2BayonetCharge.dll in this checkout.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateNotNullOrEmpty()]
    [string]$GameRoot,

    [string]$Compiler,
    [switch]$Test
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $GameRoot).ProviderPath
if (-not (Test-Path -LiteralPath (Join-Path $root 'Easy Red 2.exe') -PathType Leaf)) {
    throw 'Pass the directory containing Easy Red 2.exe to -GameRoot.'
}

if (-not $Compiler) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere -PathType Leaf) {
        $Compiler = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\Roslyn\csc.exe' |
            Select-Object -First 1
    }
}
if (-not $Compiler -or -not (Test-Path -LiteralPath $Compiler -PathType Leaf)) {
    throw 'Install Visual Studio Build Tools with Roslyn or pass a C# 10 compatible csc.exe using -Compiler.'
}
$Compiler = (Resolve-Path -LiteralPath $Compiler).ProviderPath

$build = Join-Path $PSScriptRoot 'bin'
$output = Join-Path $build 'ER2BayonetCharge.dll'
function Get-BayonetReference([string]$Directory, [string[]]$Names) {
    foreach ($name in $Names) {
        $path = Join-Path $root "$Directory\$name.dll"
        if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing reference $path" }
        "/reference:$path"
    }
}
$common = @('/nologo','/noconfig','/nostdlib+','/langversion:10','/optimize+','/deterministic+','/warnaserror+','/utf8output','/codepage:65001')
$runtime = Get-BayonetReference 'dotnet' @('System.Private.CoreLib','System.Runtime','System.Collections','System.Console',
    'System.Runtime.InteropServices','netstandard')
$loader = Get-BayonetReference 'BepInEx\core' @('0Harmony','BepInEx.Core','BepInEx.Unity.IL2CPP','Il2CppInterop.Runtime','Il2CppInterop.Common')
$game = Get-BayonetReference 'BepInEx\interop' @('Assembly-CSharp','Il2Cppmscorlib','Il2CppSystem',
    'UnityEngine.CoreModule','UnityEngine.PhysicsModule','UnityEngine.AnimationModule','UnityEngine.AudioModule','UnityEngine.InputLegacyModule','Unity.InputSystem',
    'UnityEngine.UI','UnityEngine.UIModule','UnityEngine.TextRenderingModule','PhotonUnityNetworking','PhotonRealtime')
$sources = @('Charge.cs', 'ChargePose.cs', 'ChargeSettings.cs', 'ChargeStamina.cs', 'ChargeState.cs', 'ChargeVoice.cs', 'HitAudio.cs', 'Plugin.cs', 'TipSweep.cs', 'Withdrawal.cs') | ForEach-Object { Join-Path $PSScriptRoot "src\$_" }
New-Item -ItemType Directory -Force -Path $build | Out-Null
& $Compiler @common /target:library "/out:$output" @runtime @loader @game @sources
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed. Installation unchanged.' }
$manifest = [Reflection.AssemblyName]::GetAssemblyName($output)
$expected = (Get-FileHash -LiteralPath $output).Hash
Write-Output "Built $($manifest.Name) $($manifest.Version) - SHA256 $expected"

if ($Test) {
    $obj = Join-Path $PSScriptRoot 'obj'
    New-Item -ItemType Directory -Force -Path $obj | Out-Null
    $testDll = Join-Path $obj 'ChargeTests.dll'
    $fixtures = Get-ChildItem -LiteralPath "$PSScriptRoot\tests" -Filter '*.cs' -File | Sort-Object Name | ForEach-Object FullName
    & $Compiler @common /target:exe "/out:$testDll" @runtime @sources @fixtures
    if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
    '{"runtimeOptions":{"tfm":"net6.0","framework":{"name":"Microsoft.NETCore.App","version":"6.0.0"}}}' |
        Set-Content -LiteralPath "$obj\ChargeTests.runtimeconfig.json" -Encoding ASCII
    & dotnet $testDll
    if ($LASTEXITCODE -ne 0) { throw 'Simulation failed.' }
    & "$PSScriptRoot\tests\Verify.ps1" -Root $root -Plugin $output
}
