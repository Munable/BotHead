# PowerShell 7. Generates local archives only. Never uploads or signs anything.
[CmdletBinding()]
param([string]$Output='dist')
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Push-Location -LiteralPath $root
try {
    $out=(Resolve-Path -LiteralPath $Output).Path
    $exe=Get-Item -LiteralPath (Join-Path $out 'BotHead.exe')
    $hash=(Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $manifest=Get-Content -LiteralPath ($exe.FullName+'.sha256') -Raw
    if ($manifest.Trim() -ne ($hash+'  BotHead.exe')) { throw 'Release hash mismatch' }
    $version=$exe.VersionInfo.ProductVersion
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Unexpected product version' }

    $docs=@('README.md','LICENSE','SECURITY.md','THIRD_PARTY.md',
        'docs/START.md','docs/BUILD.md','docs/EN.md','docs/VERIFY.md','docs/RESOURCES.md',
        'docs/images/overview.png','docs/images/resources.png','docs/images/workspace.png','docs/images/native.png',
        'licenses/Apache-2.0.txt','licenses/dotnet-notices.txt','licenses/dotnet.txt','licenses/Extensions-notices.txt',
        'licenses/Json.NET.md','licenses/libgit2.txt','licenses/LibGit2Sharp.md','licenses/SystemManagement-notices.txt',
        'licenses/WindowsDesktop.txt')
    $adapters=@('adapters/Setup.ps1','adapters/colab/requirements.txt','adapters/flow/package.json','adapters/flow/package-lock.json')
    $source=@('.editorconfig','.gitignore','build.ps1','docs/开始使用.txt','tools/Resources.cmd',
        'tools/Computers.cmd','tools/Package.ps1','tools/New-AppIcon.ps1','tools/Test-Resources.cjs',
        'adapters/colab/requirements.in','BotHead/packages.lock.json','BotHead/BotHead.csproj',
        'BotHead.Tests/BotHead.Tests.csproj')+$docs+$adapters
    $source+=@(foreach ($sub in @('BotHead','BotHead.Tests')) {
        foreach ($file in Get-ChildItem -LiteralPath $sub -File | Sort-Object Name) {
            if ($file.Extension -in @('.cs','.ico','.manifest','.xaml')) {
                $sub+'/'+$file.Name
            }
        }
    })

    function New-BotHeadArchive([string]$name,[hashtable]$map) {
        $destination=Join-Path $out $name
        # The archive and manifest are the only generated paths. Check file links before writing.
        foreach ($candidate in @($destination,($destination+'.sha256'))) {
            if (Test-Path -LiteralPath $candidate) {
                $old=Get-Item -LiteralPath $candidate
                if ($old.PSIsContainer -or $old.LinkType -or $old.DirectoryName -ne $out) { throw 'Unexpected output path' }
            }
        }
        $stream=[IO.File]::Open($destination,[IO.FileMode]::Create,[IO.FileAccess]::Write,[IO.FileShare]::None)
        try {
            $zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create,$true,[Text.Encoding]::UTF8)
            try {
                foreach ($entry in ($map.Keys|Sort-Object)) {
                    if ($entry.StartsWith('/') -or $entry.Contains('..') -or $entry.Contains('\') -or $entry.Contains(':')) { throw 'Invalid archive path' }
                    $file=Get-Item -LiteralPath $map[$entry]
                    if ($file.LinkType -or $file.PSIsContainer -or $file.Directory.LinkTarget) { throw 'Unexpected source link' }
                    $level=if ($file.Extension -eq '.exe') { [IO.Compression.CompressionLevel]::NoCompression } else { [IO.Compression.CompressionLevel]::Optimal }
                    $part=$zip.CreateEntry($entry,$level)
                    $part.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
                    $writer=$part.Open()
                    try {
                        $reader=$file.OpenRead()
                        try { $reader.CopyTo($writer) } finally { $reader.Dispose() }
                    } finally { $writer.Dispose() }
                }
            } finally { $zip.Dispose() }
        } finally { $stream.Dispose() }
        $test=[IO.Compression.ZipFile]::OpenRead($destination)
        try {
            if ($test.Entries.Count -ne $map.Count) { throw 'File count changed' }
            foreach ($entry in $test.Entries) {
                if (!$map.ContainsKey($entry.FullName)) { throw 'Unexpected archive entry' }
                $inputFile=$entry.Open()
                try {
                    $actual=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($inputFile))
                } finally { $inputFile.Dispose() }
                if ($actual -ne (Get-FileHash -Algorithm SHA256 -LiteralPath $map[$entry.FullName]).Hash) { throw 'Archive verification failed' }
            }
        } finally { $test.Dispose() }
        $digest=(Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash.ToLowerInvariant()
        ($digest+'  '+$name) | Set-Content -LiteralPath ($destination+'.sha256') -Encoding Ascii
        [pscustomobject]@{Name=$name;Entries=$map.Count;Bytes=(Get-Item -LiteralPath $destination).Length;SHA256=$digest}
    }

    $release=@{'BotHead.exe'=$exe.FullName;'BotHead.exe.sha256'=($exe.FullName+'.sha256');'开始使用.txt'='docs/开始使用.txt'}
    foreach ($cmd in (@('工作室资源.cmd','电脑与小屏.cmd')+$adapters)) { $release[$cmd]=Join-Path $out $cmd }
    foreach ($file in $docs) { $release[$file]=$file }
    $files=@{}
    foreach ($file in $source) { $files[$file]=$file }
    New-BotHeadArchive "BotHead-$version-win-x64.zip" $release
    New-BotHeadArchive "BotHead-$version-source.zip" $files
} finally { Pop-Location }
