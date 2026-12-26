# Builds publish\BumpTop-v<version>-setup.exe: publishes the app self-contained, then runs Inno Setup.
#
#   packaging\build-release.ps1           for trying it out, unsigned
#   packaging\build-release.ps1 -Sign     signed with the studio's certificate, as a release must be
param([switch]$Sign)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$innoSign = @()
if ($Sign) { . "$(Split-Path $root)\tools\sign.ps1"; if (-not $canSign) { throw 'not signed: log in to SimplySign Desktop, then build again' } }
$version = ([xml](Get-Content "$root\src\BumpTop\BumpTop.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'No <Version> in BumpTop.csproj' }

$stage = "$root\publish\stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
dotnet publish "$root\src\BumpTop" -c Release -r win-x64 --self-contained true -o $stage -p:DebugType=none --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
if ($Sign) { Set-Signature "$stage\BumpTop*" }
# the licences of what is shipped; .NET's come from the SDK that published it
$dotnet = Split-Path (Get-Command dotnet).Source
Copy-Item "$root\THIRD-PARTY-NOTICES.txt" $stage
Copy-Item "$dotnet\LICENSE.txt" "$stage\dotnet-LICENSE.txt"
Copy-Item "$dotnet\ThirdPartyNotices.txt" "$stage\dotnet-ThirdPartyNotices.txt"

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'ISCC.exe not found - install Inno Setup 6' }
& $iscc /Q @innoSign "/DAppVersion=$version" "$PSScriptRoot\BumpTop.iss"
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }

$exe = "$root\publish\BumpTop-v$version-setup.exe"
"$exe  $([math]::Round((Get-Item $exe).Length / 1MB, 1)) MB  sha256 $((Get-FileHash $exe -Algorithm SHA256).Hash)"
