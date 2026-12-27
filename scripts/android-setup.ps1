# Ставит всё, что нужно для сборки QuantumHub Mobile, в одну папку и ничего не пишет на системный диск.
#
#   .\scripts\android-setup.ps1                       # в D:\apps\AndroidDev
#   .\scripts\android-setup.ps1 -Root E:\AndroidDev
#
# Внутри: свой .NET SDK с workload android (системный .NET не трогается и права администратора не нужны),
# Microsoft OpenJDK 21, Android SDK и свой кеш NuGet. Установка Android SDK принимает его лицензию.
# Повторный запуск пропускает то, что уже стоит. Собирает потом scripts\android-build.ps1.
param(
    [string]$Root = 'D:\apps\AndroidDev',
    [string]$DotnetChannel = '11.0'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$dotnetDir = Join-Path $Root 'dotnet'
$jdkDir    = Join-Path $Root 'jdk-21'
$sdkDir    = Join-Path $Root 'android-sdk'
$nugetDir  = Join-Path $Root 'nuget'
$tmpDir    = Join-Path $Root 'tmp'
New-Item -ItemType Directory -Force $Root, $tmpDir, $nugetDir | Out-Null

# Кеши NuGet и .NET тоже уводим с системного диска.
$env:NUGET_PACKAGES = $nugetDir
$env:DOTNET_CLI_HOME = $Root
$env:DOTNET_ROOT = $dotnetDir
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:TEMP = $tmpDir
$env:TMP = $tmpDir
$dotnet = Join-Path $dotnetDir 'dotnet.exe'

Write-Host '== .NET SDK'
if (-not (Test-Path $dotnet)) {
    $installer = Join-Path $tmpDir 'dotnet-install.ps1'
    Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile $installer
    & $installer -Channel $DotnetChannel -InstallDir $dotnetDir -NoPath
}
& $dotnet --version

Write-Host '== workload android'
$workloads = & $dotnet workload list
if (-not ($workloads -match '^\s*android\s')) {
    & $dotnet workload install android --skip-sign-check
    if ($LASTEXITCODE -ne 0) { throw 'workload install android failed' }
}

Write-Host '== JDK 21'
if (-not (Test-Path (Join-Path $jdkDir 'bin\java.exe'))) {
    $zip = Join-Path $tmpDir 'jdk21.zip'
    Invoke-WebRequest 'https://aka.ms/download-jdk/microsoft-jdk-21-windows-x64.zip' -OutFile $zip
    $unpack = Join-Path $tmpDir 'jdk'
    Remove-Item -Recurse -Force $unpack -ErrorAction SilentlyContinue
    Expand-Archive $zip $unpack
    Move-Item (Get-ChildItem $unpack -Directory | Select-Object -First 1).FullName $jdkDir
    Remove-Item $zip
}
# java пишет версию в stderr, а Windows PowerShell 5.1 при Stop считает это ошибкой.
cmd /c "`"$(Join-Path $jdkDir 'bin\java.exe')`" -version 2>&1"

Write-Host '== Android SDK'
# Нужные пакеты знает сам .NET for Android: пустой проект и цель InstallAndroidDependencies.
$probe = Join-Path $tmpDir 'probe'
Remove-Item -Recurse -Force $probe -ErrorAction SilentlyContinue
& $dotnet new android -o $probe --force | Out-Null
& $dotnet build $probe -t:InstallAndroidDependencies `
    "-p:AndroidSdkDirectory=$sdkDir" "-p:JavaSdkDirectory=$jdkDir" -p:AcceptAndroidSDKLicenses=True
if ($LASTEXITCODE -ne 0) { throw 'InstallAndroidDependencies failed' }
Remove-Item -Recurse -Force $probe

Write-Host "Готово: $Root"
