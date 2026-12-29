# #<UNRV>
# Packs the Markdown Viewer plugin into artifacts\markdown\qh.markdown.qhp.
# It is not a part of the bundled set (publish.ps1): with its copy of WinUI the package takes over 30 MB.
param(
    [string]$Output = (Join-Path $PSScriptRoot '..\artifacts\markdown'),
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$viewer = Join-Path $repo 'companions\QuantumHub.MarkdownViewer'
$plugin = Join-Path $Output 'qh.markdown'
$package = Join-Path $Output 'qh.markdown.qhp'

foreach ($old in $plugin, $package) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
New-Item -ItemType Directory -Force $plugin | Out-Null

# The launcher does not notice that the place to look for .NET has changed, so the old one has to go first (see publish.ps1).
Get-ChildItem (Join-Path $viewer 'obj') -Recurse -Filter 'apphost.exe' -ErrorAction SilentlyContinue | Remove-Item -Force
dotnet publish $viewer -c $Configuration -o (Join-Path $plugin 'companion') --nologo -v q -p:QhPrivateRuntime=true -p:DebugType=none
if ($LASTEXITCODE -ne 0) { throw 'Publishing the viewer failed.' }

Copy-Item (Join-Path $repo 'plugins\QuantumHub.Plugin.Markdown\plugin.jsonc'), (Join-Path $repo 'LICENSE.md'), (Join-Path $repo 'NOTICE'), (Join-Path $repo 'THIRD-PARTY-NOTICES.md') $plugin

# WinUI ships with the viewer, so its terms and notices do too.
$sdk = Join-Path $env:USERPROFILE '.nuget\packages\microsoft.windowsappsdk.winui'
$version = ([xml](Get-Content (Join-Path $repo 'Directory.Packages.props'))).SelectSingleNode("//PackageVersion[@Include='Microsoft.WindowsAppSDK.WinUI']").Version
foreach ($file in 'license.txt', 'NOTICE.txt') {
    $source = Join-Path $sdk "$version\$file"
    if (Test-Path $source) { Copy-Item $source (Join-Path $plugin "Microsoft.WindowsAppSDK.$file") }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($plugin, $package, [IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host ('Packed {0}, {1:0.0} MB' -f $package, ((Get-Item $package).Length / 1MB))
