$ErrorActionPreference = 'Stop'
$spRoot = $PSScriptRoot
$env:SOUND_PRISON_ROOT = $spRoot
$env:DOTNET_CLI_HOME = Join-Path $spRoot '.dotnet'
$env:NUGET_PACKAGES = Join-Path $spRoot '.nuget'
$env:DOTNET_NOLOGO = '1'
$spDotnet = Join-Path $spRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $spDotnet)) { $spDotnet = 'dotnet.exe' }
$spOutput = Join-Path $spRoot 'src\SoundPrison.Cli\bin\Release\net10.0\soundprison.dll'
if (-not (Test-Path -LiteralPath $spOutput)) {
    & $spDotnet build (Join-Path $spRoot 'src\SoundPrison.Cli') -c Release "-p:RestoreConfigFile=$spRoot\NuGet.Config" -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
& $spDotnet $spOutput @args
exit $LASTEXITCODE
