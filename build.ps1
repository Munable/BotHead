[CmdletBinding()]
param(
    [switch]$Test,
    [switch]$Publish,
    [string]$OutDir="dist",
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version="0.8.2"
)

$ErrorActionPreference="Stop"
$originalRoot=$env:DOTNET_ROOT
$originalTelemetry=$env:DOTNET_CLI_TELEMETRY_OPTOUT
$originalLogo=$env:DOTNET_NOLOGO

function Invoke-BotHeadBuild {
    # Keep the executable's product version and embedded symbols independent
    # of whether this build used a Git checkout or the release source ZIP.
    & $dotnet @args "-p:LabBuild=false" "-p:IncludeSourceRevisionInInformationalVersion=false" `
        "-p:EnableSourceControlManagerQueries=false" "-p:EnableSourceLink=false"
    if ($LASTEXITCODE) { throw "dotnet exit $LASTEXITCODE" }
}

Push-Location -LiteralPath $PSScriptRoot
try {
    $dotnet=if (Test-Path -LiteralPath ".tools\sdk\dotnet.exe") {
        (Resolve-Path -LiteralPath ".tools\sdk\dotnet.exe").Path
    } else {
        (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
    }
    $env:DOTNET_ROOT=Split-Path -Parent $dotnet
    $env:DOTNET_CLI_TELEMETRY_OPTOUT="1"
    $env:DOTNET_NOLOGO="1"
    Invoke-BotHeadBuild build BotHead -c Release "-p:Version=$Version"
    if ($Test) {
        Invoke-BotHeadBuild run --project BotHead.Tests -c Release "-p:Version=$Version"
    }
    if ($Publish) {
        $params=@(
            'publish','BotHead','-c','Release','-r','win-x64','--self-contained','true',
            '-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true',
            '-p:EnableCompressionInSingleFile=true',"-p:Version=$Version",'-o',$OutDir
        )
        Invoke-BotHeadBuild @params
        Copy-Item -LiteralPath 'tools/Resources.cmd' -Destination (Join-Path $OutDir '工作室资源.cmd')
        Copy-Item -LiteralPath 'tools/Computers.cmd' -Destination (Join-Path $OutDir '电脑与小屏.cmd')
        $hash=Get-FileHash -LiteralPath (Join-Path $OutDir "BotHead.exe") -Algorithm SHA256
        $hash.Hash.ToLowerInvariant()+"  BotHead.exe" |
            Set-Content -LiteralPath (Join-Path $OutDir "BotHead.exe.sha256") -Encoding Ascii
        $hash
    }
} finally {
    $env:DOTNET_ROOT=$originalRoot
    $env:DOTNET_CLI_TELEMETRY_OPTOUT=$originalTelemetry
    $env:DOTNET_NOLOGO=$originalLogo
    Pop-Location
}
