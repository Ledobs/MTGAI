# PowerShell 7. Keep all changes to the tool environment local to this invocation.
param([ValidateSet('test','windows','android','install-android','dependencies','publish-windows')]
      [string]$Action = 'windows')
$ErrorActionPreference = 'Stop'
$tools = Join-Path $env:LOCALAPPDATA 'DeckLabDev'
$old = @{}
foreach ($key in 'PATH','DOTNET_ROOT','ANDROID_HOME','JAVA_HOME','DOTNET_CLI_TELEMETRY_OPTOUT') {
    $old[$key] = [Environment]::GetEnvironmentVariable($key,'Process')
}
function Invoke-DeckLabTool {
    param([string]$Executable,[string[]]$Arguments)
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Échec de $Executable ($LASTEXITCODE)." }
}
Push-Location $PSScriptRoot
try {
    if (Test-Path "$tools\dotnet\dotnet.exe") {
        $env:DOTNET_ROOT = "$tools\dotnet"
        $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
    }
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    if ((Test-Path "$tools\jdk") -or !$env:JAVA_HOME) { $env:JAVA_HOME = "$tools\jdk" }
    if ((Test-Path "$tools\android") -or !$env:ANDROID_HOME) { $env:ANDROID_HOME = "$tools\android" }
    $win = 'net11.0-windows10.0.19041.0'
    $android = 'net11.0-android'
    switch ($Action) {
        'dependencies' {
            # Use only after reading and accepting the Google Android SDK license.
            Invoke-DeckLabTool dotnet @('build','App','-t:InstallAndroidDependencies','-f',$android,
                "-p:AndroidSdkDirectory=$env:ANDROID_HOME","-p:JavaSdkDirectory=$env:JAVA_HOME",
                '-p:AcceptAndroidSdkLicenses=True','-p:AndroidInstallJavaDependencies=True')
        }
        'test' { Invoke-DeckLabTool dotnet @('test','Tests','--nologo') }
        'windows' { Invoke-DeckLabTool dotnet @('run','--project','App','-f',$win) }
        'publish-windows' {
            Invoke-DeckLabTool dotnet @('publish','App','-c','Release','-f',$win,'-r','win-x64',
                '--self-contained','true','-p:PublishReadyToRun=false',"-p:ArtifactsPath=$tools\uiout",
                '-o',"$tools\windows-ui")
        }
        'android' {
            Invoke-DeckLabTool dotnet @('build','App','-f',$android,'-c','Debug')
            Get-ChildItem "$tools\out\bin\DeckLab.App\debug_$android" -Filter '*-Signed.apk'
        }
        'install-android' {
            $file = "$tools\out\bin\DeckLab.App\debug_$android\ca.decklab.personal-Signed.apk"
            if (!(Test-Path $file)) { throw 'Compiler d''abord la cible android.' }
            $adb = "$env:ANDROID_HOME\platform-tools\adb.exe"
            Invoke-DeckLabTool $adb @('install','-r',$file)
            Invoke-DeckLabTool $adb @('shell','monkey','-p','ca.decklab.personal','1')
        }
    }
} finally {
    Pop-Location
    foreach ($key in $old.Keys) { [Environment]::SetEnvironmentVariable($key,$old[$key],'Process') }
}
