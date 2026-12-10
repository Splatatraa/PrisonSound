param([switch]$Setup, [switch]$Package, [string]$PackageDirectory)
$ErrorActionPreference = 'Stop'
$spRoot = Split-Path $PSScriptRoot -Parent
$spTools = Join-Path $spRoot '.tools'
$spProject = Join-Path $spRoot 'src\SoundPrison.Studio'
$spSdk = Join-Path $spTools 'dotnet\dotnet.exe'
$env:DOTNET_CLI_HOME = Join-Path $spRoot '.dotnet'
$env:NUGET_PACKAGES = Join-Path $spRoot '.nuget'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

function Invoke-Checked {
    param([string]$Program, [string[]]$Arguments)
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program exited with code $LASTEXITCODE" }
}

function Expand-Tool {
    param([string]$Url, [string]$Archive, [string]$Folder, [string[]]$Entries = @())
    $spArchive = Join-Path $spTools $Archive
    $spTarget = Join-Path $spTools $Folder
    New-Item -ItemType Directory -Force -Path $spTarget | Out-Null
    if (-not (Test-Path -LiteralPath $spArchive)) {
        Invoke-Checked 'curl.exe' @('--fail', '--location', '--retry', '2', $Url, '--output', "$spArchive.partial")
        Move-Item -LiteralPath "$spArchive.partial" -Destination $spArchive
    }
    Invoke-Checked 'tar.exe' (@('-xf', $spArchive, '-C', $spTarget) + $Entries)
}

Push-Location $spRoot
try {
    if ($Setup) {
        if (-not (Test-Path -LiteralPath $spSdk)) {
            Expand-Tool 'https://dotnetcli.blob.core.windows.net/dotnet/Sdk/10.0.200/dotnet-sdk-10.0.200-win-x64.zip' 'sdk.zip' 'dotnet'
        }
        if (-not (Test-Path -LiteralPath (Join-Path $spTools 'godot\Godot_v4.7.2-stable_mono_win64'))) {
            Expand-Tool 'https://downloads.godotengine.org/?version=4.7.2&flavor=stable&slug=mono_win64.zip&platform=windows.64' 'godot.zip' 'godot'
        }
        if (-not (Test-Path -LiteralPath (Join-Path $spTools 'ffmpeg\ffmpeg-9.1-essentials_build'))) {
            Expand-Tool 'https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip' 'ffmpeg.zip' 'ffmpeg'
        }
        if ($Package -and -not (Test-Path -LiteralPath (Join-Path $spTools 'godot-export\templates\windows_release_x86_64.exe'))) {
            Expand-Tool 'https://downloads.godotengine.org/?version=4.7.2&flavor=stable&slug=mono_export_templates.tpz&platform=templates' 'templates.tpz' 'godot-export' @('templates/windows_debug_x86_64.exe', 'templates/windows_release_x86_64.exe')
        }
        Get-ChildItem -LiteralPath $spTools -File | Where-Object Extension -in '.zip','.tpz' |
            Get-FileHash -Algorithm SHA256 | ConvertTo-Json | Set-Content -Encoding utf8 -LiteralPath (Join-Path $spTools 'sha256.json')
    }
    if (-not (Test-Path -LiteralPath $spSdk)) {
        $spSdk = (Get-Command dotnet.exe -ErrorAction Stop).Source
    } else {
        $env:DOTNET_ROOT = Split-Path $spSdk -Parent
        $env:PATH = "$env:DOTNET_ROOT;$env:PATH"
    }
    foreach ($spComponent in @('src/SoundPrison.Cli','tests/SoundPrison.Tests','src/SoundPrison.Studio')) {
        $spMode = if ($spComponent.EndsWith('.Studio')) { 'Debug' } else { 'Release' }
        Invoke-Checked $spSdk @('build', $spComponent, '-c', $spMode, "-p:RestoreConfigFile=$spRoot\NuGet.Config", '-p:NuGetAudit=false')
    }
    if ($Package) {
        $spExport = if ($PackageDirectory) { [IO.Path]::GetFullPath($PackageDirectory) } else { Join-Path $spRoot 'dist\Sound Prison Studio' }
        $spBin = Join-Path $spExport 'tools'
        New-Item -ItemType Directory -Force -Path $spExport,$spBin | Out-Null
        $spGodot = (Get-ChildItem -LiteralPath (Join-Path $spTools 'godot') -Filter '*mono*console.exe' -Recurse | Select-Object -First 1).FullName
        $spApp = Join-Path $spExport 'Sound Prison Studio.exe'
        $spLog = Join-Path $spRoot 'dist\export.log'
        Invoke-Checked $spGodot @('--headless', '--path', $spProject, '--log-file', $spLog, '--export-release', 'Windows Desktop', $spApp)
        if (Select-String -Quiet -LiteralPath $spLog -Pattern 'error.*.NET|Export .NET Project|Build Failed' -ErrorAction SilentlyContinue) {
            throw "Godot export logged a .NET error. See $spLog."
        }
        $spFfmpeg = Get-ChildItem -LiteralPath (Join-Path $spTools 'ffmpeg') -Filter 'ffmpeg.exe' -Recurse | Select-Object -First 1
        Copy-Item -LiteralPath $spFfmpeg.FullName,(Join-Path $spFfmpeg.DirectoryName 'ffprobe.exe') -Destination $spBin -Force
        Get-ChildItem -LiteralPath (Split-Path $spFfmpeg.DirectoryName -Parent) -File | Copy-Item -Destination $spBin -Force
        $spDocs = Join-Path $spExport 'docs'
        New-Item -ItemType Directory -Force -Path $spDocs | Out-Null
        Copy-Item -LiteralPath (Join-Path $spRoot 'README.md') -Destination $spExport -Force
        Copy-Item -LiteralPath (Join-Path $spRoot 'docs\THIRD-PARTY.md') -Destination $spDocs -Force
        Copy-Item -LiteralPath (Join-Path $spRoot 'docs\VALIDATION.md') -Destination $spDocs -Force
        $spPresets = Join-Path $spExport 'presets'
        New-Item -ItemType Directory -Force -Path $spPresets | Out-Null
        Copy-Item -LiteralPath (Join-Path $spRoot 'presets\violet-release.json') -Destination $spPresets -Force
        $spPreview = Join-Path $spRoot 'outputs\comparatif-bandes\apres'
        if (Test-Path -LiteralPath (Join-Path $spPreview 'sound-prison.json')) {
            Copy-Item -LiteralPath (Join-Path $spPreview 'sound-prison.replay.json') -Destination (Join-Path $spPresets 'bands-preview.replay.json') -Force
            Copy-Item -LiteralPath (Join-Path $spPreview 'sound-prison.wav') -Destination (Join-Path $spPresets 'bands-preview.wav') -Force
        }
        $spCavernPreview = Join-Path $spRoot 'outputs\caverne-casse-finale'
        if (-not (Test-Path -LiteralPath (Join-Path $spCavernPreview 'sound-prison.json'))) {
            $spCavernPreview = Join-Path $spRoot 'outputs\prototype-caverne-final'
        }
        if (Test-Path -LiteralPath (Join-Path $spCavernPreview 'sound-prison.json')) {
            Copy-Item -LiteralPath (Join-Path $spCavernPreview 'sound-prison.replay.json') -Destination (Join-Path $spPresets 'cavern-preview.replay.json') -Force
            Copy-Item -LiteralPath (Join-Path $spCavernPreview 'sound-prison.wav') -Destination (Join-Path $spPresets 'cavern-preview.wav') -Force
            $spOriginal = Join-Path $spCavernPreview 'ecoutes\original.wav'
            if (Test-Path -LiteralPath $spOriginal) {
                Copy-Item -LiteralPath $spOriginal -Destination (Join-Path $spPresets 'cavern-preview-original.wav') -Force
            }
        }
        $spConsole = Join-Path $spExport 'cli'
        Invoke-Checked $spSdk @('publish', 'src/SoundPrison.Cli', '-c', 'Release', '-r', 'win-x64',
            '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:DebugType=none', "-p:RestoreConfigFile=$spRoot\NuGet.Config",
            '-p:NuGetAudit=false', '-o', $spConsole)
    }
}
finally { Pop-Location }
