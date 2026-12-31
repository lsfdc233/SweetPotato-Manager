#Requires -Version 7.4
# Interactive Windows desktop test. Use a separate build and profile for each run.
$ErrorActionPreference = 'Stop'
$work = [IO.Directory]::CreateTempSubdirectory("spcm-ui-").FullName
Write-Host "Test directory $work"
Push-Location (Split-Path $PSScriptRoot)
try {
    $src = Join-Path $work src
    $out = Join-Path $work gui
    $profileDir = New-Item -ItemType Directory "$work/profile"
    New-Item -ItemType Directory "$src/docs/releases" | Out-Null
    foreach ($dir in 'Assets','Services','Views','Native','licenses') { Copy-Item -LiteralPath $dir -Destination "$src/" -Recurse }
    Copy-Item LICENSE,NOTICE,ACKNOWLEDGEMENTS.md,build-licenses.ps1,build-contributors.ps1,*.cs,*.csproj,*.xaml,app.manifest,icon.ico "$src/"
    Copy-Item "docs/releases/$((Get-Content VERSION -Raw).Trim()).md" "$src/docs/releases/"
    Copy-Item "$PSScriptRoot/NavigationSmoke.cs.txt" "$src/NavigationSmoke.cs"
    $pack = New-Item -ItemType Directory "$work/SweetPotatoClient"
    '{"id":"smoke","mainClass":"test","libraries":[]}' | Set-Content "$pack/SweetPotatoClient.json"
    'fixture' | Set-Content "$pack/SweetPotatoClient.jar"
    $mods = New-Item -ItemType Directory "$pack/mods"
    'fixture' | Set-Content "$mods/long-name-for-a-local-test-mod-1.21.1-123456.jar.disabled"
    $cfg = New-Item -ItemType Directory "$profileDir/SweetPotatoClient-Manager/Data/Config" -Force
    @("clientPath: $pack", "autoCheckManager: false", "repository: http://127.0.0.1:1/fixture") | Set-Content "$cfg/config.yaml"
    & "$PSScriptRoot/../build-module.ps1" -Smoke -Output "$profileDir/fixture.zip"
    Set-Location $src
    function Replace-FixtureSource($file,$a,$b) {
        $text = Get-Content $file -Raw
        if (!$text.Contains($a)) { throw "Missing smoke test hook in $file" }
        $text.Replace($a,$b) | Set-Content $file
    }
    Replace-FixtureSource Services/AppEnvironment.cs 'Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)' ('@"' + $profileDir.FullName + '"')
    Replace-FixtureSource App.xaml.cs 'if (!ModuleHost.IsModule) NotificationService.Initialize();' ''
    Replace-FixtureSource ModuleHost.cs 'var error = new Window' ('File.WriteAllText(@"' + $profileDir.FullName + '/child-error.txt", ex.ToString()); Environment.Exit(2); var error = new Window')
    Replace-FixtureSource Views/BannerArtwork.cs 'HttpClient Http = new();' 'HttpClient Http = new(new SmokeImageHandler());'
    Replace-FixtureSource MainWindow.xaml.cs 'RootGrid.Loaded += MainWindow_Loaded;' 'RootGrid.Loaded += MainWindow_Loaded; RootGrid.Loaded += RunSmoke;'
    dotnet build SweetPotatoClient-Manager.csproj -c Release -r win-x64 -o "$out/"
    if ($LASTEXITCODE) { throw "Smoke build failed" }
    $process = Start-Process -FilePath "$out/SweetPotato Manager.exe" -WindowStyle Hidden -PassThru
    if (!$process.WaitForExit(180000)) { throw "Smoke timeout" }
    $log = Get-Content "$profileDir/result.log"
    $log
    if ($process.ExitCode -ne 0 -or $log[-1] -ne 'PASS') { throw "Smoke failed, exit code $($process.ExitCode)" }
    Write-Host "Verified clean process exit"
    $id = '24c6e957698c46bc9334b650b26cc10e'
    $appRoot = "$profileDir/SweetPotatoClient-Manager"
    $module = "$appRoot/models/$id"
    New-Item -ItemType Directory -Force "$appRoot/Config/ModuleTrust" | Out-Null
    (Get-FileHash "$module/module.dll").Hash | Set-Content "$appRoot/Config/ModuleTrust/$id.sha256" -NoNewline
    $child = Start-Process -FilePath "$out/SweetPotato Manager.exe" -ArgumentList '--module',$id -WindowStyle Hidden -PassThru
    if (!$child.WaitForExit(90000)) { throw "Module timeout" }
    if (Test-Path "$profileDir/child-error.txt") { throw (Get-Content "$profileDir/child-error.txt" -Raw) }
    if ($child.ExitCode -ne 0 -or (Get-Content "$module/module-result.log" -Raw) -ne 'PASS') { throw 'Module smoke failed' }
    $definition = Get-Content "$module/festival-star.spfw" -Raw | ConvertFrom-Json
    if ($definition.id -ne 'sweetpotato:festival-star' -or $definition.stages.Count -notin (1..32)) { throw 'Invalid SPFW sample' }
    Write-Host 'PASS module controls, keyframes, preview, SPFW and APNG'
} finally { Pop-Location }
