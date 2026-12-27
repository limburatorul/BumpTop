# Builds publish\DeskLabs-v<version>-setup.exe: publishes the app self-contained, then runs Inno Setup.
#
#   packaging\build-release.ps1                          for trying it out, unsigned
#   packaging\build-release.ps1 -Sign                    signed with the studio's certificate, as a release must be
#   packaging\build-release.ps1 -Publish -Notes "..."    signed, and released on GitHub
#
# This repository is local. The public one, limburatorul/desk-labs, is a fork of the original BumpTop with this source in
# its folder "modern": every release is one commit there, a tag on it, and the installer. Installed copies read the latest
# release and run the installer only when its size and SHA-256 are the ones GitHub publishes (Updater.cs).
param([switch]$Sign, [switch]$Publish, [string]$Notes)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$repo = 'limburatorul/desk-labs'; $branch = 'modern'
if ($Publish) {
    if (-not $Notes) { throw '-Publish needs -Notes' }
    if ($Notes.Contains('"')) { throw 'no double quotes in -Notes: Windows PowerShell breaks them on the way to git' }
    if (git -C $root status --porcelain) { throw 'uncommitted changes: a release must match its source' }
    $Sign = $true
}
$innoSign = @()
if ($Sign) { . "$(Split-Path $root)\tools\sign.ps1"; if (-not $canSign) { throw 'not signed: log in to SimplySign Desktop, then build again' } }
$version = ([xml](Get-Content "$root\src\DeskLabs\DeskLabs.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'No <Version> in DeskLabs.csproj' }

dotnet run --project "$root\tests\DeskLabs.Check" | Select-Object -Last 1
if ($LASTEXITCODE -ne 0) { throw 'the checks failed: nothing is built from a failing tree' }

$stage = "$root\publish\stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
dotnet publish "$root\src\DeskLabs" -c Release -r win-x64 --self-contained true -o $stage -p:DebugType=none --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }
if ($Sign) { Set-Signature "$stage\DeskLabs*" }
# the licences of what is shipped; .NET's come from the SDK that published it
$dotnet = Split-Path (Get-Command dotnet).Source
Copy-Item "$root\THIRD-PARTY-NOTICES.txt" $stage
Copy-Item "$dotnet\LICENSE.txt" "$stage\dotnet-LICENSE.txt"
Copy-Item "$dotnet\ThirdPartyNotices.txt" "$stage\dotnet-ThirdPartyNotices.txt"

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'ISCC.exe not found - install Inno Setup 6' }
& $iscc /Q @innoSign "/DAppVersion=$version" "$PSScriptRoot\DeskLabs.iss"
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }

$exe = "$root\publish\DeskLabs-v$version-setup.exe"
"$exe  $([math]::Round((Get-Item $exe).Length / 1MB, 1)) MB  sha256 $((Get-FileHash $exe -Algorithm SHA256).Hash)"

if ($Publish) {
    function Invoke-Git { & git @args; if ($LASTEXITCODE -ne 0) { throw "git $args" } }
    $fork = Join-Path ([IO.Path]::GetTempPath()) "desklabs-fork-$PID"
    $env:GIT_AUTHOR_NAME = $env:GIT_COMMITTER_NAME = 'limburatorul'
    $env:GIT_AUTHOR_EMAIL = $env:GIT_COMMITTER_EMAIL = 'limburatorul@users.noreply.github.com'
    # only the last commit and the names of its files: the original's source is half a gigabyte
    Invoke-Git clone -q --no-checkout --depth 1 --filter=blob:none -b $branch "https://github.com/$repo.git" $fork
    Invoke-Git -C $fork fetch -q $root HEAD
    Invoke-Git -C $fork read-tree HEAD
    Invoke-Git -C $fork rm -r -q --cached modern
    Invoke-Git -C $fork read-tree --prefix=modern/ FETCH_HEAD
    Invoke-Git -C $fork commit -q -m "Desk Labs $version" -m $Notes -m (git -C $root log -1 '--format=%(trailers:key=Co-Authored-By)' | Out-String).Trim()
    if ((git -C $fork rev-parse HEAD:modern) -ne (git -C $root rev-parse 'HEAD^{tree}')) { throw 'the public source is not this source' }
    # Release order: the commit is pushed, the tag is that commit, then the release on the tag.
    Invoke-Git -C $fork push -q origin "HEAD:$branch"
    Invoke-Git -C $fork tag "v$version"
    Invoke-Git -C $fork push -q origin "v$version"
    gh release create "v$version" $exe --repo $repo --verify-tag --title "Desk Labs $version" --notes $Notes
    if ($LASTEXITCODE -ne 0) { throw 'gh release create failed' }
    Invoke-Git -C $root tag "v$version"
    Remove-Item $fork -Recurse -Force
}
