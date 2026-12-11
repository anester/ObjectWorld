# Publishes the last commit to artifacts\publish, a copy of ObjectWorld you can use while the
# repository is being worked on.
#
# It builds from a snapshot of HEAD in %TEMP%, so uncommitted (half-finished) work is left out and
# nothing in the repository's bin and obj folders is touched.
#
# Usage: publish.bat [-Run]
param([switch]$Run)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$out = Join-Path $repo 'artifacts\publish'
$exe = Join-Path $out 'app\ObjectWorld.Desktop.exe'

$running = Get-Process ObjectWorld.Desktop -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($running) {
    Write-Host 'The published ObjectWorld is running. Close it first.'
    exit 1
}

$work = Join-Path ([IO.Path]::GetTempPath()) "ow-publish-$([guid]::NewGuid().ToString('N'))"
$source = Join-Path $work 'source'
$staging = Join-Path $work 'out'
try {
    New-Item -ItemType Directory -Force $source | Out-Null
    $commit = git -C $repo log -1 --format='%h %s'
    Write-Host "Publishing $commit"
    $archive = Join-Path $work 'source.tar'
    git -C $repo archive --format=tar -o $archive HEAD
    if ($LASTEXITCODE -ne 0) { throw 'git archive failed.' }
    # Windows' own tar; Expand-Archive fails when Windows PowerShell is started from PowerShell 7.
    & "$env:SystemRoot\System32\tar.exe" -xf $archive -C $source
    if ($LASTEXITCODE -ne 0) { throw 'Unpacking the snapshot failed.' }

    # --disable-build-servers: nothing keeps the temporary folder open afterwards.
    dotnet publish (Join-Path $source 'src\ObjectWorld.Desktop') -c Release -o (Join-Path $staging 'app') -v q -nologo --disable-build-servers
    if ($LASTEXITCODE -ne 0) { throw 'Publishing the app failed.' }

    # Each extension build copies its output to the snapshot's artifacts\extensions.
    foreach ($project in Get-ChildItem (Join-Path $source 'extensions') -Filter *.csproj -Recurse -Depth 1) {
        # NU1903 (a package with a published advisory) stays a warning here: an advisory published
        # after a commit shouldn't stop you publishing it.
        dotnet build $project.FullName -c Release -v q -nologo --disable-build-servers -p:WarningsNotAsErrors=NU1903
        if ($LASTEXITCODE -ne 0) { throw "Building $($project.BaseName) failed." }
    }
    Copy-Item (Join-Path $source 'artifacts\extensions') (Join-Path $staging 'extensions') -Recurse
    Copy-Item (Join-Path $source 'samples') (Join-Path $staging 'samples') -Recurse

    Set-Content (Join-Path $staging 'ObjectWorld.bat') -Encoding ascii -Value @(
        '@echo off'
        'start "" "%~dp0app\ObjectWorld.Desktop.exe" --extensions "%~dp0extensions" --trust-extension-folder "%~dp0extensions" %*'
    )
    Set-Content (Join-Path $staging 'version.txt') $commit

    # Replace the old copy only now that everything has built.
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
    Copy-Item $staging $out -Recurse
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "Published to $out"
Write-Host "Start it with $out\ObjectWorld.bat"
if ($Run) { & (Join-Path $out 'ObjectWorld.bat') }
