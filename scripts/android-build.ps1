# Собирает приложение QuantumHub Mobile тем, что поставил scripts\android-setup.ps1.
#
#   .\scripts\android-build.ps1                       # Debug APK
#   .\scripts\android-build.ps1 -Configuration Release
#   .\scripts\android-build.ps1 -Install              # и сразу поставить на телефон по adb
#   .\scripts\android-build.ps1 -Install -Device 192.168.1.120:5555
#
# Release подписывается ключом из scripts\android-key.ps1. Без ключа он не собирается: отладочная подпись у каждого
# компьютера своя, и обновление с другой подписью Android поверх не ставит.
#
# APK кладётся в artifacts\mobile.
param(
    [string]$Root = 'D:\apps\AndroidDev',
    [string]$Configuration = 'Debug',
    [string]$Signing = (Join-Path $Root 'signing'),
    [switch]$Install,
    [string]$Device = ''
)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path (Join-Path $PSScriptRoot '..')
$project = Join-Path $repo 'mobile\QuantumHub.Mobile.App\QuantumHub.Mobile.App.csproj'
$sdkDir = Join-Path $Root 'android-sdk'
$jdkDir = Join-Path $Root 'jdk-21'
$dotnet = Join-Path $Root 'dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { throw "Нет $dotnet. Сначала запусти scripts\android-setup.ps1." }

$env:DOTNET_ROOT = Join-Path $Root 'dotnet'
$env:DOTNET_CLI_HOME = $Root
$env:NUGET_PACKAGES = Join-Path $Root 'nuget'
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$props = @("-p:AndroidSdkDirectory=$sdkDir", "-p:JavaSdkDirectory=$jdkDir")

$sign = @()
if ($Configuration -eq 'Release') {
    $store = Join-Path $Signing 'quantumhub.keystore'
    $password = Join-Path $Signing 'password.txt'
    if (-not (Test-Path $store) -or -not (Test-Path $password)) { throw "Нет ключа в $Signing. Сначала запусти scripts\android-key.ps1." }
    # Пароль уходит файлом, чтобы не попасть в журнал сборки.
    $sign = @('-p:AndroidKeyStore=true', "-p:AndroidSigningKeyStore=$store", '-p:AndroidSigningKeyAlias=quantumhub',
        "-p:AndroidSigningStorePass=file:$password", "-p:AndroidSigningKeyPass=file:$password")
}

# Платформа под TargetFramework проекта ставится один раз, потом это быстрая проверка.
& $dotnet build $project -t:InstallAndroidDependencies @props -p:AcceptAndroidSDKLicenses=True -v q
if ($LASTEXITCODE -ne 0) { throw 'InstallAndroidDependencies failed' }

& $dotnet build $project -c $Configuration @props @sign -v m
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

$apk = Get-ChildItem (Join-Path $repo "mobile\QuantumHub.Mobile.App\bin\$Configuration") -Recurse -Filter '*-Signed.apk' |
    Sort-Object LastWriteTime | Select-Object -Last 1
if (-not $apk) { throw 'APK not found' }
$out = Join-Path $repo 'artifacts\mobile'
New-Item -ItemType Directory -Force $out | Out-Null
$target = Join-Path $out "QuantumHub-$Configuration.apk"
Copy-Item $apk.FullName $target -Force
Write-Host "APK: $target"

if ($Install) {
    $adb = Join-Path $sdkDir 'platform-tools\adb.exe'
    $args = @()
    if ($Device) { $args += @('-s', $Device) }
    & $adb @args install -r $target
    if ($LASTEXITCODE -ne 0) { throw 'adb install failed' }
}
