# Создаёт ключ, которым подписан релизный APK, и случайный пароль к нему. Нужен один раз.
#
# Храни копию папки отдельно и никому не отдавай: без этого ключа новая версия не встанет поверх старой,
# а с ним кто угодно выпустит обновление от имени QuantumHub. В репозиторий он не кладётся.
param(
    [string]$Root = 'D:\apps\AndroidDev',
    [string]$Signing = (Join-Path $Root 'signing')
)

$ErrorActionPreference = 'Stop'
$store = Join-Path $Signing 'quantumhub.keystore'
$password = Join-Path $Signing 'password.txt'
if ((Test-Path $store) -or (Test-Path $password)) { throw "Ключ уже есть: $Signing. Новый сломал бы обновления." }
New-Item -ItemType Directory -Force $Signing | Out-Null

$bytes = New-Object byte[] 24
$random = [Security.Cryptography.RandomNumberGenerator]::Create()
$random.GetBytes($bytes)
$random.Dispose()
$text = [BitConverter]::ToString($bytes).Replace('-', '')
# Две строки: apksigner читает из одного файла сначала пароль хранилища, потом пароль ключа.
[IO.File]::WriteAllText($password, "$text`n$text`n")

# keytool пишет ход работы в stderr, а PowerShell 5.1 принял бы это за ошибку.
$ErrorActionPreference = 'Continue'
& (Join-Path $Root 'jdk-21\bin\keytool.exe') -genkeypair -keystore $store -storetype PKCS12 -alias quantumhub -keyalg RSA -keysize 4096 `
    -validity 10950 -dname 'CN=QuantumDevTeam' '-storepass:file' $password '-keypass:file' $password
if ($LASTEXITCODE -ne 0) { throw 'keytool failed' }
Write-Host "Ключ: $store"
