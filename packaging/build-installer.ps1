$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$Dist = Join-Path $Root "dist"
$Publish = Join-Path $Dist "publish"
$HelperPublish = Join-Path $Dist "helper-publish"
$Config = if ($env:CONFIG) { $env:CONFIG } else { "Release" }

if (Test-Path $Publish) { Remove-Item $Publish -Recurse -Force }
New-Item -ItemType Directory -Force -Path $Publish, $Dist | Out-Null

dotnet test (Join-Path $Root "tests\WinDevManage.Tests\WinDevManage.Tests.csproj") -c $Config --nologo
if ($LASTEXITCODE -ne 0) { throw "tests failed" }

dotnet publish (Join-Path $Root "src\WinDevManage.App\WinDevManage.App.csproj") `
  -c $Config -r win-x64 --self-contained true -p:PublishSingleFile=false -o $Publish
if ($LASTEXITCODE -ne 0) { throw "app publish failed" }

dotnet publish (Join-Path $Root "src\WinDevManage.Helper\WinDevManage.Helper.csproj") `
  -c $Config -r win-x64 --self-contained true -p:PublishSingleFile=false -o $HelperPublish
if ($LASTEXITCODE -ne 0) { throw "helper publish failed" }

Copy-Item (Join-Path $HelperPublish "WinDevManage.Helper.exe") (Join-Path $Publish "WinDevManage.Helper.exe") -Force
Get-ChildItem $HelperPublish -Filter *.dll | ForEach-Object {
  $dest = Join-Path $Publish $_.Name
  if (-not (Test-Path $dest)) {
    Copy-Item $_.FullName $dest
  }
}

$makensis = Get-Command makensis -ErrorAction SilentlyContinue
if ($null -eq $makensis) {
  Write-Host "NSIS (makensis) が見つからないため、発行物だけ作成した。"
  Write-Host "Published app: $Publish\WinDevManage.exe"
  exit 0
}

& makensis (Join-Path $Root "packaging\windevmanage.nsi")
if ($LASTEXITCODE -ne 0) { throw "makensis failed" }

Write-Host "Installer: $Dist\WinDevManage-Setup-x64.exe"
