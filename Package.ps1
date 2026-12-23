param([string]$MakeNSIS = 'makensis.exe')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $compiler = (Get-Command $MakeNSIS -CommandType Application -ErrorAction Stop).Source
    $version = ([xml](Get-Content -LiteralPath Eleven.csproj -Raw)).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a three-part version' }
    $dist = New-Item -ItemType Directory -Force -Path "bin/dist/$version"
    $stage = New-Item -ItemType Directory -Path (Join-Path $dist.FullName ([guid]::NewGuid().ToString('N')))
    & .\Build.ps1 -OutputDir $stage.FullName
    $expected = @(
        'Eleven.exe', 'LICENSE', 'README.md', 'connection.example.json', 'Markdig-LICENSE.txt',
        'microsoft.netcore.app.runtime.win-x64-LICENSE.txt',
        'microsoft.netcore.app.runtime.win-x64-THIRD-PARTY-NOTICES.txt',
        'microsoft.windowsdesktop.app.runtime.win-x64-LICENSE.txt'
    )
    if (Compare-Object $expected (Get-ChildItem -Force -LiteralPath $stage.FullName).Name) {
        throw 'Unexpected package contents. Inspect the staging directory before publishing.'
    }
    $setup = Join-Path $dist.FullName 'Eleven-Setup-x64.exe'
    $zip = Join-Path $dist.FullName 'Eleven-Portable-x64.zip'
    & $compiler /V2 /INPUTCHARSET UTF8 "/DVERSION=$version" "/DSTAGE=$($stage.FullName)" "/DOUTPUT=$setup" .\Installer.nsi
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
    $files = $expected | ForEach-Object { Join-Path $stage.FullName $_ }
    Compress-Archive -LiteralPath $files -DestinationPath $zip -CompressionLevel NoCompression -Force
    Get-FileHash -LiteralPath $setup,$zip -Algorithm SHA256 | ForEach-Object {
        '{0}  {1}' -f $_.Hash.ToLowerInvariant(), (Split-Path -Leaf $_.Path)
    } | Set-Content -LiteralPath (Join-Path $dist.FullName 'SHA256SUMS.txt') -Encoding ascii
    Write-Output "Release assets in $($dist.FullName)"
} finally { Pop-Location }
