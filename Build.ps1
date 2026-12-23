$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o release
    if($LASTEXITCODE -ne 0) { throw 'Build failed' }
    Copy-Item -LiteralPath 'Markdig-LICENSE.txt' -Destination release
    (Get-Content README.md -Encoding UTF8 -Raw).Replace('(release/Eleven.exe)','(Eleven.exe)') | Set-Content -LiteralPath 'release/README.md' -Encoding UTF8
    $assets=Get-Content obj/project.assets.json -Raw | ConvertFrom-Json
    $packages=$assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
    foreach ($name in @('microsoft.netcore.app.runtime.win-x64','microsoft.windowsdesktop.app.runtime.win-x64')){
        $relative=$assets.targets.'net8.0-windows7.0/win-x64'.PSObject.Properties.Name | Where-Object { $_ -like "$name/*" } | Select-Object -First 1
        if(!$relative){$relative=$assets.project.frameworks.'net8.0-windows7.0'.downloadDependencies | Where-Object {$_.name -eq $name} | ForEach-Object { "$name/" + (($_.version.Split(',')[0]).Trim('[',' ')) }}
        if(!$relative){throw "Missing runtime package $name"}
        Get-ChildItem -LiteralPath (Join-Path $packages $relative) -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)' } | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination (Join-Path 'release' "$name-$($_.BaseName).txt")
        }
    }
    $test=Start-Process -FilePath '.\release\Eleven.exe' -ArgumentList '--test' -WindowStyle Hidden -PassThru
    if(!$test.WaitForExit(45000)){throw 'Test timed out'}
    if($test.ExitCode -ne 0){throw 'See checks.log'}
    Get-Content checks.log
} finally { Pop-Location }
