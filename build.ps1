[CmdletBinding()]
param(
    [switch]$Test,
    [switch]$Publish,
    [string]$OutDir="dist",
    [string]$TestDir="artifacts\tests",
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version="0.9.7"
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
        Invoke-BotHeadBuild build BotHead.Tests -c Release "-p:Version=$Version"
        $tests='BotHead.Tests\bin\Release\net10.0-windows10.0.19041.0\BotHead.Tests.dll'
        foreach($suite in @('software','resources','connections','studio','studio-ui','station','station-recovery','station-discovery','station-routing','station-processes','station-mcp','station-ui','station-journey','station-render')) {
            $params=@($tests,"--$suite")
            if ($suite.StartsWith('station') -or $suite -in @('studio-ui','connections')) { $params += Join-Path $TestDir $suite }
            & $dotnet @params
            if ($LASTEXITCODE) { throw "Failed $suite with exit $LASTEXITCODE" }
        }
    }
    if ($Publish) {
        $params=@(
            'publish','BotHead','-c','Release','-r','win-x64','--self-contained','true',
            '-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true',
            '-p:EnableCompressionInSingleFile=true',"-p:Version=$Version",'-o',$OutDir
        )
        Invoke-BotHeadBuild @params
        Copy-Item -LiteralPath 'tools/Resources.cmd' -Destination (Join-Path $OutDir '主机工作台.cmd')
        Copy-Item -LiteralPath 'tools/Update.cmd' -Destination (Join-Path $OutDir '原位更新.cmd')
        Copy-Item -LiteralPath 'tools/Update-BotHead.ps1' -Destination $OutDir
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
