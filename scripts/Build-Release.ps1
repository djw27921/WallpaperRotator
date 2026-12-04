[CmdletBinding()]
param()

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$project = Split-Path -Parent $PSScriptRoot
$launcherSource = Join-Path $project 'app\assets\Launcher.cs'
$icon = Join-Path $project 'app\assets\wallpaper.ico'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The Windows .NET Framework C# compiler was not found.'
}

$source = Get-Content -LiteralPath $launcherSource -Raw -Encoding UTF8
$version = [regex]::Match($source, 'AssemblyVersion\("(\d+\.\d+\.\d+)\.\d+"\)').Groups[1].Value
if (-not $version) { throw 'Could not read the launcher version.' }

$dist = Join-Path $project 'dist'
$archive = Join-Path $dist ('WallpaperRotator-v' + $version + '-windows.zip')
[void][IO.Directory]::CreateDirectory($dist)
$temp = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('WallpaperRotator-build-' + [Guid]::NewGuid().ToString('N'))))
$package = Join-Path $temp.FullName 'package'

try {
    [void][IO.Directory]::CreateDirectory($package)
    foreach ($item in @('app', 'images', 'docs', 'scripts', 'LICENSE', 'README.md')) {
        Copy-Item -LiteralPath (Join-Path $project $item) -Destination $package -Recurse
    }

    $launcher = Join-Path $package '启动壁纸轮播.exe'
    & $compiler /nologo /codepage:65001 /target:winexe /optimize+ /reference:System.Windows.Forms.dll "/win32icon:$icon" "/out:$launcher" $launcherSource
    if ($LASTEXITCODE -ne 0) { throw "Launcher compilation failed with exit code $LASTEXITCODE." }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $newArchive = Join-Path $temp.FullName 'release.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory($package, $newArchive)
    Copy-Item -LiteralPath $newArchive -Destination $archive -Force
    Get-Item -LiteralPath $archive
} finally {
    $tempPath = [IO.Path]::GetFullPath($temp.FullName)
    $tempParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if ($tempPath.StartsWith($tempParent, [StringComparison]::OrdinalIgnoreCase) -and
        [IO.Path]::GetFileName($tempPath) -match '^WallpaperRotator-build-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $tempPath -Recurse -Force
    }
}
