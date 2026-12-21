[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet("colab","flow","media")][string]$Adapter)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$toolsRoot = Join-Path $env:LOCALAPPDATA "BotHead\tools"
$cachePath = Join-Path $toolsRoot "cache"
[void](New-Item -ItemType Directory -Path $cachePath -Force)

function Get-VerifiedDownload([string]$Uri,[string]$Path,[string]$Sha) {
    if (!(Test-Path -LiteralPath $Path) -or (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Sha) {
        Invoke-WebRequest -Uri $Uri -UseBasicParsing -OutFile $Path -TimeoutSec 150
    }
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $Sha) {
        throw "File has changed. Stopped before installing."
    }
}
function Invoke-AdapterTool([string]$Program,[string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) {throw "The adapter installer exited with $LASTEXITCODE."}
}
Add-Type -AssemblyName System.IO.Compression.FileSystem

if ($Adapter -eq 'colab') {
    $uvPath = Join-Path $toolsRoot 'uv-0.14.0.exe'
    $wheel = Join-Path $cachePath 'uv-0.14.0.whl'
    Get-VerifiedDownload 'https://files.pythonhosted.org/packages/bf/58/06a44d31faa6c149eb8ff52b5f8788a1a7ab49a99600d648c49c96d0f53d/uv-0.14.0-py3-none-win_amd64.whl' $wheel 'bf2aa77b0798ddc74520593c4a89f37deca603761eec08a792587a934f42ecb3'
    $zip=[IO.Compression.ZipFile]::OpenRead($wheel)
    try {
        $entry=$zip.GetEntry('uv-0.14.0.data/scripts/uv.exe')
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $uvPath, $true)
    } finally { $zip.Dispose() }
    $env:UV_CACHE_DIR = Join-Path $cachePath 'uv'
    $env:UV_PYTHON_INSTALL_DIR = Join-Path $toolsRoot 'python'
    $env:UV_LINK_MODE = 'copy'
    $env:UV_NO_PROGRESS = '1'
    $venv = Join-Path $toolsRoot 'colab'
    if (!(Test-Path -LiteralPath (Join-Path $venv 'Scripts\python.exe'))) {
        Invoke-AdapterTool $uvPath @('venv',$venv,'--python','3.12.16','--managed-python','--no-project','--no-config','--system-certs')
    }
    Invoke-AdapterTool $uvPath @('pip','install','--no-config','--system-certs','--only-binary=:all:','--require-hashes','--python',(Join-Path $venv 'Scripts\python.exe'),'-r',(Join-Path $PSScriptRoot 'colab\requirements.txt'))
    Invoke-AdapterTool (Join-Path $venv 'Scripts\colab.exe') @('usage','--help')
}
if ($Adapter -eq 'flow') {
    $npmPath = (Get-Command npm.cmd -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    $dir = Join-Path $toolsRoot 'flow-1'
    [void](New-Item -ItemType Directory -Force -Path $dir)
    foreach ($leaf in @('package-lock.json','package.json')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "flow\$leaf") -Destination (Join-Path $dir $leaf)
    }
    Push-Location -LiteralPath $dir
    try {
        Invoke-AdapterTool $npmPath @('ci','--ignore-scripts','--no-audit','--no-fund','--registry=https://registry.npmjs.org/')
        Invoke-AdapterTool (Join-Path $dir 'node_modules\node-win-x64\bin\node.exe') @('--version')
    } finally { Pop-Location }
}
if ($Adapter -eq 'media') {
    $archive = Join-Path $cachePath 'ffmpeg-9.1.zip'
    Get-VerifiedDownload 'https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip' $archive 'b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd'
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $dir=Join-Path $toolsRoot 'media'
        [void](New-Item -ItemType Directory -Force -Path $dir)
        foreach ($leaf in @('ffmpeg.exe','ffprobe.exe','LICENSE','README.txt')) {
            $entry = $zip.Entries | Where-Object {$_.Name -eq $leaf} | Select-Object -First 1
            if ($entry) { [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $dir $leaf),$true) }
        }
        Invoke-AdapterTool (Join-Path $dir 'ffprobe.exe') @('-version')
    } finally { $zip.Dispose() }
}
