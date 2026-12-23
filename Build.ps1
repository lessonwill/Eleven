param([string]$OutputDir = 'release')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:ContinuousIntegrationBuild=true -o $OutputDir
    if($LASTEXITCODE -ne 0) { throw 'Build failed' }
    Copy-Item -LiteralPath 'LICENSE','Markdig-LICENSE.txt','README.md','connection.example.json' -Destination $OutputDir
    $assets=Get-Content obj/project.assets.json -Raw | ConvertFrom-Json
    $packages=$assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
    foreach ($name in @('microsoft.netcore.app.runtime.win-x64','microsoft.windowsdesktop.app.runtime.win-x64')){
        $relative=$assets.targets.'net8.0-windows7.0/win-x64'.PSObject.Properties.Name | Where-Object { $_ -like "$name/*" } | Select-Object -First 1
        if(!$relative){$relative=$assets.project.frameworks.'net8.0-windows7.0'.downloadDependencies | Where-Object {$_.name -eq $name} | ForEach-Object { "$name/" + (($_.version.Split(',')[0]).Trim('[',' ')) }}
        if(!$relative){throw "Missing runtime package $name"}
        Get-ChildItem -LiteralPath (Join-Path $packages $relative) -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)' } | ForEach-Object {
            Copy-Item -LiteralPath $_.FullName -Destination (Join-Path $OutputDir "$name-$($_.BaseName).txt")
        }
    }
    $test=Start-Process -FilePath (Join-Path $OutputDir 'Eleven.exe') -ArgumentList '--test' -WindowStyle Hidden -PassThru
    if(!$test.WaitForExit(45000)){throw 'Test timed out'}
    if($test.ExitCode -ne 0){throw 'See checks.log'}
    Get-Content checks.log
} finally { Pop-Location }
