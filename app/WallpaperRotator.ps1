# Wallpaper Rotator for Windows
# - Reads images from the project's images folder (not subfolders).
# - Uses natural filename order, e.g. 2.jpg comes before 10.jpg.
# - Changes the desktop wallpaper every 10 seconds.
# - Runs silently in the system tray; click the tray icon for controls.

param([switch]$Preview)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$script:AppRoot = [System.IO.Path]::GetFullPath((Split-Path -Parent $PSCommandPath))
$script:ImageRoot = Join-Path (Split-Path -Parent $script:AppRoot) 'images'
$script:AppName = '图片壁纸轮播'
$script:TickMilliseconds = 10000
$script:ImageExtensions = @(
    '.jpg', '.jpeg', '.jfif', '.png', '.bmp', '.dib', '.gif', '.tif',
    '.tiff', '.webp', '.avif', '.ico', '.heic', '.heif', '.jxl', '.psd',
    '.dds', '.tga', '.exr', '.hdr', '.pcx', '.ras', '.sgi', '.pnm',
    '.pbm', '.pgm', '.ppm', '.xbm'
)
$script:Images = @()
$script:SlideshowItems = @()
$script:CurrentIndex = -1
$script:CurrentFrameIndex = -1
$script:IsPaused = $false
$script:NativeSlideshowActive = $false
$script:DynamicColorEnabled = $false
$script:DynamicFrameCount = 8
$script:DynamicFrameVersion = 'v5'
$script:ExitRequested = $false
$script:LastError = ''
$script:AppDataRoot = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'WallpaperRotator'
$script:LegacyCacheRoot = Join-Path $script:AppDataRoot 'Cache'
$script:LegacyDynamicCacheRoot = Join-Path $script:AppDataRoot 'DynamicCache'
$script:CacheRoot = $null
$script:DynamicCacheRoot = $null
$script:CachePlaylistPath = $null
$script:SettingsPath = Join-Path $script:AppRoot 'settings.json'
$script:SessionStatePath = Join-Path $script:AppDataRoot 'SessionState.json'
$script:OriginalDesktopState = $null
$script:OriginalStateRestored = $false
$script:SessionEndingHandler = $null
$script:ProcessExitHandler = $null
$script:LaserOverlay = $null
$script:LaserOverlaySourcePath = ''
$script:LaserOverlayFailed = $false
$script:LaserEnabled = $true
$script:LaserColorEnabled = $false
$script:SprayEnabled = $true
$script:SimultaneousLasers = $false
$script:LaserTemplatePoints = @()
$script:OwnsMutex = $false
$script:Mutex = $null
$script:Window = $null
$script:TrayIcon = $null
$script:ContextMenu = $null
$script:StatusItem = $null
$script:PreviousItem = $null
$script:NextItem = $null
$script:PauseItem = $null
$script:DynamicColorItem = $null
$script:LaserItem = $null
$script:LaserColorItem = $null
$script:SprayItem = $null
$script:SimultaneousLasersItem = $null
$script:ReloadItem = $null
$script:OpenFolderItem = $null
$script:ExitItem = $null
$script:Timer = $null
$script:AppIcon = $null
$script:OwnsIcon = $false
$script:CleanedUp = $false

if (-not (Test-Path -LiteralPath (Join-Path $script:AppRoot 'WallpaperNative.cs') -PathType Leaf)) {
    throw '缺少 WallpaperNative.cs。请把程序文件完整放在同一个文件夹中。'
}

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName Accessibility
$nativeReferences = @(
    [System.Drawing.Bitmap].Assembly.Location
    [System.Windows.Forms.Timer].Assembly.Location
    [Accessibility.IAccessible].Assembly.Location
)
$nativeSources = @(Join-Path $script:AppRoot 'WallpaperNative.cs')
if ($Preview) { $nativeSources += Join-Path $script:AppRoot 'WallpaperPreview.cs' }
Add-Type -Path $nativeSources -ReferencedAssemblies $nativeReferences
[WallpaperRotator.Native]::EnableHighDpiAwareness()
[System.Windows.Forms.Application]::EnableVisualStyles()

function Limit-Text {
    param(
        [string]$Text,
        [int]$MaximumLength
    )

    if ($null -eq $Text) { return '' }
    if ($Text.Length -le $MaximumLength) { return $Text }
    if ($MaximumLength -le 3) { return $Text.Substring(0, $MaximumLength) }
    return $Text.Substring(0, $MaximumLength - 3) + '...'
}

function Get-NaturalSortKey {
    param([string]$Name)

    try {
        $normalized = $Name.Normalize([System.Text.NormalizationForm]::FormC)
    } catch {
        $normalized = $Name
    }

    $lower = $normalized.ToLowerInvariant()
    return [regex]::Replace($lower, '(\d+)', {
        param($match)
        return $match.Value.PadLeft(20, [char]'0')
    })
}

function Get-ImageFiles {
    $entries = New-Object System.Collections.Generic.List[object]
    $files = Get-ChildItem -LiteralPath $script:ImageRoot -File -ErrorAction Stop

    foreach ($item in $files) {
        if ($script:ImageExtensions -notcontains $item.Extension) { continue }
        if ($item.Name.StartsWith('~$', [System.StringComparison]::Ordinal)) { continue }

        $entries.Add([pscustomobject]@{
            Path = $item.FullName
            Name = $item.Name
            SortKey = (Get-NaturalSortKey $item.Name)
        }) | Out-Null
    }

    $sorted = $entries | Sort-Object -Property @(
        @{ Expression = { $_.SortKey }; Ascending = $true },
        @{ Expression = { $_.Name }; Ascending = $true }
    )

    return @($sorted)
}

function Get-CachePath {
    param([string]$SourcePath)

    $item = Get-Item -LiteralPath $SourcePath -Force -ErrorAction Stop
    $identity = $SourcePath.ToLowerInvariant() + '|' + $item.Length + '|' + $item.LastWriteTimeUtc.Ticks + '|convert-v3'
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($identity)
        $hash = [System.BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '')
    } finally {
        $sha.Dispose()
    }

    return Join-Path $script:CacheRoot ($hash.Substring(0, 32) + '.png')
}

function Convert-ImageWithDrawing {
    param(
        [string]$SourcePath,
        [string]$DestinationPath
    )

    $sourceBytes = [System.IO.File]::ReadAllBytes($SourcePath)
    $stream = New-Object System.IO.MemoryStream(, $sourceBytes)
    $image = $null
    $bitmap = $null
    $graphics = $null

    try {
        $image = [System.Drawing.Image]::FromStream($stream)

        try {
            $orientation = 1
            if ($null -ne $image.PropertyIdList -and ($image.PropertyIdList -contains 0x0112)) {
                $orientation = [int]$image.GetPropertyItem(0x0112).Value[0]
            }

            switch ($orientation) {
                2 { $image.RotateFlip([System.Drawing.RotateFlipType]::RotateNoneFlipX) }
                3 { $image.RotateFlip([System.Drawing.RotateFlipType]::Rotate180FlipNone) }
                4 { $image.RotateFlip([System.Drawing.RotateFlipType]::RotateNoneFlipY) }
                5 { $image.RotateFlip([System.Drawing.RotateFlipType]::Rotate90FlipX) }
                6 { $image.RotateFlip([System.Drawing.RotateFlipType]::Rotate90FlipNone) }
                7 { $image.RotateFlip([System.Drawing.RotateFlipType]::Rotate270FlipX) }
                8 { $image.RotateFlip([System.Drawing.RotateFlipType]::Rotate270FlipNone) }
            }
        } catch {
            # Orientation metadata is optional; continue with the unrotated image.
        }

        $scale = [Math]::Min(1.0, [Math]::Min(7680.0 / $image.Width, 4320.0 / $image.Height))
        $width = [Math]::Max(1, [int][Math]::Round($image.Width * $scale))
        $height = [Math]::Max(1, [int][Math]::Round($image.Height * $scale))

        $bitmap = New-Object System.Drawing.Bitmap($width, $height, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.Clear([System.Drawing.Color]::White)
        $graphics.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
        $graphics.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $graphics.DrawImage($image, 0, 0, $width, $height)
        $bitmap.Save($DestinationPath, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally {
        if ($null -ne $graphics) { $graphics.Dispose() }
        if ($null -ne $bitmap) { $bitmap.Dispose() }
        if ($null -ne $image) { $image.Dispose() }
        $stream.Dispose()
    }
}

function Convert-ImageWithFfmpeg {
    param(
        [string]$SourcePath,
        [string]$DestinationPath
    )

    $ffmpegCommand = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $ffmpegCommand) { return $false }

    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = $ffmpegCommand.Source
    $startInfo.Arguments = '-hide_banner -loglevel error -y -i "' + $SourcePath + '" -frames:v 1 -update 1 "' + $DestinationPath + '"'
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.RedirectStandardOutput = $true

    $process = [System.Diagnostics.Process]::Start($startInfo)
    try {
        $stderr = $process.StandardError.ReadToEnd()
        $stdout = $process.StandardOutput.ReadToEnd()
        if (-not $process.WaitForExit(60000)) {
            $process.Kill()
            throw 'ffmpeg 转换超时。'
        }
        if ($process.ExitCode -ne 0) {
            throw ('ffmpeg 转换失败：' + $stderr.Trim())
        }
    } finally {
        $process.Dispose()
    }

    return (Test-Path -LiteralPath $DestinationPath -PathType Leaf)
}

function Convert-ImageToCache {
    param([string]$SourcePath)

    if (-not [System.IO.Directory]::Exists($script:CacheRoot)) {
        [System.IO.Directory]::CreateDirectory($script:CacheRoot) | Out-Null
    }

    $cachePath = Get-CachePath -SourcePath $SourcePath
    if ((Test-Path -LiteralPath $cachePath -PathType Leaf) -and ((Get-Item -LiteralPath $cachePath).Length -gt 0)) {
        return $cachePath
    }

    $tempPath = $cachePath + '.tmp.png'
    if (Test-Path -LiteralPath $tempPath) {
        Remove-Item -LiteralPath $tempPath -Force
    }

    $drawingError = $null
    try {
        Convert-ImageWithDrawing -SourcePath $SourcePath -DestinationPath $tempPath
    } catch {
        $drawingError = $_.Exception.Message
        if (Test-Path -LiteralPath $tempPath) {
            Remove-Item -LiteralPath $tempPath -Force
        }

        try {
            $ffmpegSucceeded = Convert-ImageWithFfmpeg -SourcePath $SourcePath -DestinationPath $tempPath
        } catch {
            throw ('无法读取图片“' + [System.IO.Path]::GetFileName($SourcePath) + '”：' + $_.Exception.Message)
        }

        if (-not $ffmpegSucceeded) {
            throw ('无法读取图片“' + [System.IO.Path]::GetFileName($SourcePath) + '”：' + $drawingError)
        }
    }

    if (-not (Test-Path -LiteralPath $tempPath -PathType Leaf)) {
        throw ('转换图片失败：' + [System.IO.Path]::GetFileName($SourcePath))
    }

    if (Test-Path -LiteralPath $cachePath) {
        Remove-Item -LiteralPath $cachePath -Force
    }
    [System.IO.File]::Move($tempPath, $cachePath)
    return $cachePath
}

function Get-DynamicFramePath {
    param(
        [string]$BaseImagePath,
        [int]$FrameIndex
    )

    $hashName = [System.IO.Path]::GetFileNameWithoutExtension($BaseImagePath)
    return Join-Path $script:DynamicCacheRoot ($hashName + '-hue-' + $script:DynamicFrameVersion + '-' + $FrameIndex.ToString('00') + '.jpg')
}

function Ensure-DynamicFrames {
    param($ImageItem)

    if ($null -ne $ImageItem.Frames -and $ImageItem.Frames.Count -eq $script:DynamicFrameCount) {
        return
    }

    if (-not [System.IO.Directory]::Exists($script:DynamicCacheRoot)) {
        [System.IO.Directory]::CreateDirectory($script:DynamicCacheRoot) | Out-Null
    }

    $frames = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $script:DynamicFrameCount; $i++) {
        $framePath = Get-DynamicFramePath -BaseImagePath $ImageItem.Path -FrameIndex $i
        $frameIsValid = (Test-Path -LiteralPath $framePath -PathType Leaf) -and
            ((Get-Item -LiteralPath $framePath).Length -gt 0)

        if (-not $frameIsValid) {
            $hue = [int][Math]::Round($i * 360.0 / $script:DynamicFrameCount)
            $tempPath = $framePath + '.tmp.jpg'
            if (Test-Path -LiteralPath $tempPath) {
                Remove-Item -LiteralPath $tempPath -Force
            }

            try {
                $created = [WallpaperRotator.ImageEffects]::CreateHueFrame($ImageItem.Path, $tempPath, $hue)
                if (-not $created -or -not (Test-Path -LiteralPath $tempPath -PathType Leaf) -or
                    (Get-Item -LiteralPath $tempPath).Length -eq 0) {
                    throw ('无法生成动态色彩帧：' + $ImageItem.Name)
                }

                if (Test-Path -LiteralPath $framePath) {
                    Remove-Item -LiteralPath $framePath -Force
                }
                [System.IO.File]::Move($tempPath, $framePath)
            } finally {
                if (Test-Path -LiteralPath $tempPath) {
                    Remove-Item -LiteralPath $tempPath -Force -ErrorAction SilentlyContinue
                }
            }
        }
        $frames.Add($framePath) | Out-Null
    }

    $ImageItem.Frames = $frames.ToArray()
}

function Build-SlideshowItems {
    $items = New-Object System.Collections.Generic.List[object]

    for ($sourceIndex = 0; $sourceIndex -lt $script:Images.Count; $sourceIndex++) {
        $image = $script:Images[$sourceIndex]

        if ($script:DynamicColorEnabled) {
            Ensure-DynamicFrames -ImageItem $image
            for ($frameIndex = 0; $frameIndex -lt $image.Frames.Count; $frameIndex++) {
                $items.Add([pscustomobject]@{
                    Path = $image.Frames[$frameIndex]
                    Name = $image.Name
                    SourcePath = $image.SourcePath
                    SourceIndex = $sourceIndex
                    FrameIndex = $frameIndex
                    FrameCount = $image.Frames.Count
                }) | Out-Null
            }
        } else {
            $items.Add([pscustomobject]@{
                Path = $image.Path
                Name = $image.Name
                SourcePath = $image.SourcePath
                SourceIndex = $sourceIndex
                FrameIndex = 0
                FrameCount = 1
            }) | Out-Null
        }
    }

    return $items.ToArray()
}

function Initialize-CacheDirectories {
    param([string]$ProjectId)

    $mode = if ($Preview) { 'Preview' } else { 'Tray' }
    $root = Join-Path (Join-Path (Join-Path $script:AppDataRoot 'Projects') $ProjectId) $mode
    $script:CacheRoot = Join-Path $root 'Cache'
    $script:DynamicCacheRoot = Join-Path $root 'DynamicCache'
    $script:CachePlaylistPath = Join-Path $root 'Playlists.json'

    $legacyRoots = @($script:LegacyCacheRoot, $script:LegacyDynamicCacheRoot)
    $legacyRoots += @($legacyRoots | ForEach-Object { Join-Path $_ 'Preview' })
    $legacyFiles = @(foreach ($legacyRoot in $legacyRoots) {
        Get-ChildItem -LiteralPath $legacyRoot -File -ErrorAction SilentlyContinue
    })
    $legacySize = ($legacyFiles | Measure-Object -Property Length -Sum).Sum
    Write-Verbose ('旧版共享缓存：{0} 个文件，{1:N1} MiB' -f $legacyFiles.Count, ($legacySize / 1MB))
}

function Update-CacheRetention {
    param([object[]]$Playlist)

    try {
        if ($Playlist.Count -eq 0) { return }
        $current = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        foreach ($item in $Playlist) { [void]$current.Add($item.Path) }
        foreach ($image in $script:Images) {
            [void]$current.Add($image.CachePath)
            [void]$current.Add($image.Path)
        }

        $previous = @()
        if (Test-Path -LiteralPath $script:CachePlaylistPath -PathType Leaf) {
            $record = Get-Content -LiteralPath $script:CachePlaylistPath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($current.SetEquals([string[]]@($record.Current))) {
                $previous = @($record.Previous)
            } else {
                $previous = @($record.Current)
            }
        }

        $protected = [System.Collections.Generic.HashSet[string]]::new($current, [StringComparer]::OrdinalIgnoreCase)
        foreach ($path in $previous) { [void]$protected.Add([string]$path) }
        $desktopPaths = @(Get-ActiveDesktopWallpaperPaths)
        $desktopPaths += (Get-DesktopWallpaperState).Wallpaper
        foreach ($wallpaper in $desktopPaths) {
            if ($wallpaper) { [void]$protected.Add([IO.Path]::GetFullPath($wallpaper)) }
        }
        if ($null -ne $script:OriginalDesktopState -and $script:OriginalDesktopState.Wallpaper) {
            [void]$protected.Add([IO.Path]::GetFullPath($script:OriginalDesktopState.Wallpaper))
        }
        if (Test-Path -LiteralPath $script:SessionStatePath -PathType Leaf) {
            $savedState = Get-Content -LiteralPath $script:SessionStatePath -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($savedState.Wallpaper) { [void]$protected.Add([IO.Path]::GetFullPath($savedState.Wallpaper)) }
        }

        $temporaryRecord = $script:CachePlaylistPath + '.tmp'
        try {
            $recordJson = @{ Current = [string[]]$current; Previous = [string[]]$previous } | ConvertTo-Json
            [IO.File]::WriteAllText($temporaryRecord, $recordJson)
            if ([IO.File]::Exists($script:CachePlaylistPath)) {
                [IO.File]::Replace($temporaryRecord, $script:CachePlaylistPath, [NullString]::Value)
            } else {
                [IO.File]::Move($temporaryRecord, $script:CachePlaylistPath)
            }
        } finally {
            if ([IO.File]::Exists($temporaryRecord)) { [IO.File]::Delete($temporaryRecord) }
        }

        $cutoff = [DateTime]::UtcNow.AddDays(-30)
        $patterns = @{
            $script:CacheRoot = '^[0-9A-F]{32}(?:-laser(?:-v\d+)?)?\.png$'
            $script:DynamicCacheRoot = '^[0-9A-F]{32}(?:-laser(?:-v\d+)?)?-hue-v\d+-\d+\.jpg$'
        }
        foreach ($directory in $patterns.Keys) {
            if (-not (Test-Path -LiteralPath $directory -PathType Container)) { continue }
            foreach ($file in (Get-ChildItem -LiteralPath $directory -File)) {
                if ($file.Name -match $patterns[$directory] -and $file.LastWriteTimeUtc -lt $cutoff -and
                    -not ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -and
                    -not $protected.Contains($file.FullName)) {
                    Remove-Item -LiteralPath $file.FullName -ErrorAction SilentlyContinue
                }
            }
        }
    } catch {
        Write-Verbose ('缓存清理已跳过：' + $_.Exception.Message)
    }
}

function Update-TimerInterval {
    if ($null -eq $script:Timer) { return }

    if ($script:DynamicColorEnabled -and $script:Images.Count -gt 0) {
        $script:Timer.Interval = [Math]::Max(250, [int][Math]::Floor($script:TickMilliseconds / $script:DynamicFrameCount))
    } else {
        $script:Timer.Interval = $script:TickMilliseconds
    }
}

function Load-Settings {
    $script:DynamicColorEnabled = $false
    $script:LaserEnabled = $true
    $script:LaserColorEnabled = $false
    $script:SprayEnabled = $true
    $script:SimultaneousLasers = $false
    if (-not (Test-Path -LiteralPath $script:SettingsPath -PathType Leaf)) { return }

    try {
        $settings = Get-Content -LiteralPath $script:SettingsPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($null -ne $settings.DynamicColorEnabled) {
            $script:DynamicColorEnabled = [bool]$settings.DynamicColorEnabled
        }
        if ($null -ne $settings.LaserEnabled) {
            $script:LaserEnabled = [bool]$settings.LaserEnabled
        }
        $laserColor = $settings.PSObject.Properties['LaserColorEnabled']
        if ($null -ne $laserColor) {
            $script:LaserColorEnabled = [bool]$laserColor.Value
        }
        $spray = $settings.PSObject.Properties['SprayEnabled']
        if ($null -ne $spray -and $spray.Value -is [bool]) {
            $script:SprayEnabled = $spray.Value
        }
        $simultaneousLasers = $settings.PSObject.Properties['SimultaneousLasers']
        if ($null -ne $simultaneousLasers -and $simultaneousLasers.Value -is [bool]) {
            $script:SimultaneousLasers = $simultaneousLasers.Value
        }
    } catch { }
}

function Save-Settings {
    try {
        $settings = [pscustomobject]@{
            DynamicColorEnabled = $script:DynamicColorEnabled
            LaserEnabled = $script:LaserEnabled
            LaserColorEnabled = $script:LaserColorEnabled
            SprayEnabled = $script:SprayEnabled
            SimultaneousLasers = $script:SimultaneousLasers
        }
        $json = $settings | ConvertTo-Json
        [System.IO.File]::WriteAllText($script:SettingsPath, $json, (New-Object System.Text.UTF8Encoding($false)))
    } catch { }
}
function Get-DesktopWallpaperState {
    $values = Get-ItemProperty -LiteralPath 'HKCU:\Control Panel\Desktop'
    return [pscustomobject]@{
        Wallpaper = [string]$values.Wallpaper
        WallpaperStyle = [string]$values.WallpaperStyle
        TileWallpaper = [string]$values.TileWallpaper
    }
}

function Test-CacheWallpaperPath {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) { return $true }
    $fullPath = [System.IO.Path]::GetFullPath($Path)
    foreach ($root in @($script:CacheRoot, $script:DynamicCacheRoot, $script:LegacyCacheRoot, $script:LegacyDynamicCacheRoot)) {
        $fullRoot = [System.IO.Path]::GetFullPath($root).TrimEnd('\')
        if ($fullPath.StartsWith($fullRoot + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
            return $true
        }
    }
    return $false
}

function Get-ActiveDesktopWallpaperPaths {
    $paths = @([WallpaperRotator.DesktopSlideshow]::GetCurrentWallpaperPaths())
    if ($paths.Count -gt 0) { return $paths }
    return (Get-DesktopWallpaperState).Wallpaper
}

function Save-SessionState {
    try {
        if ($null -eq $script:OriginalDesktopState) { return }
        $directory = [System.IO.Path]::GetDirectoryName($script:SessionStatePath)
        if (-not [System.IO.Directory]::Exists($directory)) {
            [System.IO.Directory]::CreateDirectory($directory) | Out-Null
        }
        $json = $script:OriginalDesktopState | ConvertTo-Json
        [System.IO.File]::WriteAllText(
            $script:SessionStatePath,
            $json,
            (New-Object System.Text.UTF8Encoding($false)))
    } catch { }
}

function Remove-SessionStateFile {
    try {
        if ([System.IO.File]::Exists($script:SessionStatePath)) {
            [System.IO.File]::Delete($script:SessionStatePath)
        }
    } catch { }
}

function Restore-DesktopWallpaperState {
    param($State)

    if ($null -eq $State) { return $false }
    try {
        if ($null -ne $State.WallpaperStyle) {
            Set-ItemProperty -LiteralPath 'HKCU:\Control Panel\Desktop' -Name 'WallpaperStyle' -Value ([string]$State.WallpaperStyle)
        }
        if ($null -ne $State.TileWallpaper) {
            Set-ItemProperty -LiteralPath 'HKCU:\Control Panel\Desktop' -Name 'TileWallpaper' -Value ([string]$State.TileWallpaper)
        }

        if (-not [string]::IsNullOrWhiteSpace([string]$State.Wallpaper)) {
            [WallpaperRotator.DesktopSlideshow]::Stop([string]$State.Wallpaper) | Out-Null
        } else {
            [WallpaperRotator.WallpaperApi]::TrySet('') | Out-Null
        }
        return $true
    } catch {
        $script:LastError = $_.Exception.Message
        return $false
    }
}

function Restore-OriginalDesktopState {
    if ($script:OriginalStateRestored) { return }
    $script:OriginalStateRestored = $true

    try { if ($null -ne $script:Timer) { $script:Timer.Stop() } } catch { }
    try {
        if ($null -ne $script:LaserOverlay) {
            $script:LaserOverlay.Hide()
        }
    } catch { }

    if ($null -ne $script:OriginalDesktopState) {
        if (Restore-DesktopWallpaperState -State $script:OriginalDesktopState) {
            Remove-SessionStateFile
        }
    }
}

function Recover-PreviousDesktopState {
    if (-not [System.IO.File]::Exists($script:SessionStatePath)) { return }
    try {
        $previousState = Get-Content -LiteralPath $script:SessionStatePath -Raw -Encoding UTF8 | ConvertFrom-Json
        try {
            $activeWallpapers = @(Get-ActiveDesktopWallpaperPaths)
        } catch {
            $activeWallpapers = @((Get-DesktopWallpaperState).Wallpaper)
        }
        foreach ($path in $activeWallpapers) {
            if (Test-CacheWallpaperPath -Path $path) {
                if (Restore-DesktopWallpaperState -State $previousState) { Remove-SessionStateFile }
                return
            }
        }
        # The user changed the wallpaper after an unclean exit; do not override it.
        Remove-SessionStateFile
    } catch {
        Remove-SessionStateFile
    }
}

function Register-AppExitHandlers {
    try {
        $script:SessionEndingHandler = [Microsoft.Win32.SessionEndingEventHandler]{
            param($sender, $eventArgs)
            $script:ExitRequested = $true
            try { Restore-OriginalDesktopState } catch { }
        }
        [Microsoft.Win32.SystemEvents]::add_SessionEnding($script:SessionEndingHandler)

        $script:ProcessExitHandler = [System.EventHandler]{
            param($sender, $eventArgs)
            try { Restore-OriginalDesktopState } catch { }
        }
        [System.AppDomain]::CurrentDomain.add_ProcessExit($script:ProcessExitHandler)
    } catch { }
}

function Unregister-AppExitHandlers {
    try {
        if ($null -ne $script:SessionEndingHandler) {
            [Microsoft.Win32.SystemEvents]::remove_SessionEnding($script:SessionEndingHandler)
        }
    } catch { }
    try {
        if ($null -ne $script:ProcessExitHandler) {
            [System.AppDomain]::CurrentDomain.remove_ProcessExit($script:ProcessExitHandler)
        }
    } catch { }
    $script:SessionEndingHandler = $null
    $script:ProcessExitHandler = $null
}
function Update-TrayState {
    Sync-LaserOverlay
    if ($null -eq $script:TrayIcon) { return }

    $count = $script:Images.Count

    if ($null -ne $script:DynamicColorItem) {
        $script:DynamicColorItem.Enabled = $count -gt 0
        $script:DynamicColorItem.Checked = $script:DynamicColorEnabled
        if ($script:DynamicColorEnabled) {
            $script:DynamicColorItem.Text = '五颜六色（动态）：开'
        } else {
            $script:DynamicColorItem.Text = '五颜六色（动态）：关'
        }
    }

    $hasLaserTemplate = $script:LaserTemplatePoints.Count -ge 4
    if ($null -ne $script:LaserItem) {
        $script:LaserItem.Enabled = $hasLaserTemplate
        $script:LaserItem.Checked = ($script:LaserEnabled -and $hasLaserTemplate)
        if (-not $hasLaserTemplate) {
            $script:LaserItem.Text = '镭射眼：无眼位'
        } elseif ($script:LaserEnabled) {
            $script:LaserItem.Text = '镭射眼：开'
        } else {
            $script:LaserItem.Text = '镭射眼：关'
        }
    }

    if ($null -ne $script:LaserColorItem) {
        $script:LaserColorItem.Enabled = $hasLaserTemplate
        $script:LaserColorItem.Checked = $script:LaserColorEnabled
        $script:LaserColorItem.Text = if ($script:LaserColorEnabled) { '镭射变色：开' } else { '镭射变色：关' }
    }

    if ($null -ne $script:SprayItem) {
        $script:SprayItem.Enabled = $hasLaserTemplate
        $script:SprayItem.Checked = $script:SprayEnabled
        $script:SprayItem.Text = if ($script:SprayEnabled) { '喷气：开' } else { '喷气：关' }
    }

    if ($null -ne $script:SimultaneousLasersItem) {
        $hasNostrilMarkers = $script:LaserTemplatePoints.Count -ge 8
        $script:SimultaneousLasersItem.Enabled = $hasNostrilMarkers
        $script:SimultaneousLasersItem.Checked = ($hasNostrilMarkers -and $script:SimultaneousLasers)
        $script:SimultaneousLasersItem.Text = if ($hasNostrilMarkers) {
            if ($script:SimultaneousLasers) { '眼鼻同时镭射：开' } else { '眼鼻同时镭射：关' }
        } else {
            '眼鼻同时镭射：缺少鼻孔点位'
        }
    }

    if ($count -eq 0) {
        if ([string]::IsNullOrWhiteSpace($script:LastError)) {
            if ($null -ne $script:StatusItem) {
                $script:StatusItem.Text = '未找到图片（请放入图片后重新加载）'
            }
            $script:TrayIcon.Text = Limit-Text ($script:AppName + ' - 未找到图片') 63
        } else {
            if ($null -ne $script:StatusItem) {
                $script:StatusItem.Text = Limit-Text ('无法读取图片：' + $script:LastError) 100
            }
            $script:TrayIcon.Text = '无法读取图片'
        }
        if ($null -ne $script:PreviousItem) { $script:PreviousItem.Enabled = $false }
        if ($null -ne $script:NextItem) { $script:NextItem.Enabled = $false }
        if ($null -ne $script:PauseItem) {
            $script:PauseItem.Enabled = $false
            $script:PauseItem.Text = '暂停轮播'
        }
        return
    }

    if ($null -ne $script:PreviousItem) { $script:PreviousItem.Enabled = $true }
    if ($null -ne $script:NextItem) { $script:NextItem.Enabled = $true }
    if ($null -ne $script:PauseItem) {
        $script:PauseItem.Enabled = $true
        $script:PauseItem.Text = if ($script:IsPaused) { '继续轮播' } else { '暂停轮播' }
    }

    if ($script:CurrentFrameIndex -ge 0 -and $script:CurrentFrameIndex -lt $script:SlideshowItems.Count) {
        $current = $script:SlideshowItems[$script:CurrentFrameIndex]
        $statusText = ('{0}/{1}  {2}' -f ($current.SourceIndex + 1), $count, $current.Name)
        if ($script:DynamicColorEnabled) {
            $statusText += ('  色彩 {0}/{1}' -f ($current.FrameIndex + 1), $current.FrameCount)
        }
        $trayText = $current.Name
    } elseif ($script:CurrentIndex -ge 0 -and $script:CurrentIndex -lt $count) {
        $current = $script:Images[$script:CurrentIndex]
        $statusText = ('{0}/{1}  {2}' -f ($script:CurrentIndex + 1), $count, $current.Name)
        $trayText = $current.Name
    } else {
        $statusText = ('已载入 {0} 张图片' -f $count)
        $trayText = ('已载入 {0} 张图片' -f $count)
    }

    if ($script:DynamicColorEnabled) {
        $statusText = '动态彩色  |  ' + $statusText
        $trayText = '动态 | ' + $trayText
    }

    if ($script:IsPaused) {
        $statusText = '已暂停  |  ' + $statusText
        $trayText = '已暂停 | ' + $trayText
    }

    if ([string]::IsNullOrWhiteSpace($script:LastError) -eq $false) {
        $statusText = '原生淡入淡出不可用：' + $script:LastError + '  |  ' + $statusText
        $trayText = '原生效果不可用 | ' + $trayText
    }

    if ($null -ne $script:StatusItem) {
        $script:StatusItem.Text = Limit-Text $statusText 100
    }
    $script:TrayIcon.Text = Limit-Text $trayText 63
}
function Set-NativeSlideshow {
    param([int]$StartSourceIndex = 0)

    $sourceCount = $script:Images.Count
    if ($sourceCount -eq 0) { return $false }
    if ($StartSourceIndex -lt 0 -or $StartSourceIndex -ge $sourceCount) { $StartSourceIndex = 0 }

    $allItems = @(Build-SlideshowItems)
    if ($allItems.Count -eq 0) { return $false }

    $startFrameIndex = -1
    for ($i = 0; $i -lt $allItems.Count; $i++) {
        if ($allItems[$i].SourceIndex -eq $StartSourceIndex) {
            $startFrameIndex = $i
            break
        }
    }
    if ($startFrameIndex -lt 0) { $startFrameIndex = 0 }

    $ordered = New-Object System.Collections.Generic.List[object]
    for ($i = 0; $i -lt $allItems.Count; $i++) {
        $index = ($startFrameIndex + $i) % $allItems.Count
        $ordered.Add($allItems[$index]) | Out-Null
    }

    $script:SlideshowItems = $ordered.ToArray()
    $script:CurrentFrameIndex = 0
    $script:CurrentIndex = $script:SlideshowItems[0].SourceIndex

    $paths = New-Object 'System.String[]' $script:SlideshowItems.Count
    for ($i = 0; $i -lt $script:SlideshowItems.Count; $i++) {
        $paths[$i] = $script:SlideshowItems[$i].Path
    }

    $success = [WallpaperRotator.DesktopSlideshow]::Set($paths)
    if (-not $success) {
        $script:NativeSlideshowActive = $false
        throw 'Windows 原生幻灯片接口返回失败。'
    }

    $script:NativeSlideshowActive = $true
    Update-CacheRetention -Playlist $script:SlideshowItems
    Update-TimerInterval
    return $true
}

function Reload-Images {
    $oldSourcePath = $null
    if ($script:CurrentIndex -ge 0 -and $script:CurrentIndex -lt $script:Images.Count) {
        $oldSourcePath = $script:Images[$script:CurrentIndex].SourcePath
    }

    $candidates = @(Get-ImageFiles)
    $prepared = New-Object System.Collections.Generic.List[object]
    $firstError = ''
    $script:LaserOverlayFailed = $false
    $script:LaserOverlaySourcePath = ''
    try { if ($null -ne $script:LaserOverlay) { $script:LaserOverlay.Hide() } } catch { }

    foreach ($candidate in $candidates) {
        try {
            $cachePath = Convert-ImageToCache -SourcePath $candidate.Path
            $laserResult = $null
            try {
                $laserPath = Join-Path ([System.IO.Path]::GetDirectoryName($cachePath)) (
                    [System.IO.Path]::GetFileNameWithoutExtension($cachePath) + '-laser-v2.png')
                $laserResult = [WallpaperRotator.ImageEffects]::PrepareLaserImage(
                    $cachePath,
                    $laserPath,
                    237,
                    28,
                    36,
                    10,
                    3)
            } catch { }

            $displayPath = $cachePath
            $laserPoints = @()
            $laserWidth = 0
            $laserHeight = 0
            if ($null -ne $laserResult) {
                $laserWidth = [int]$laserResult.Width
                $laserHeight = [int]$laserResult.Height
                if ($laserResult.Prepared -and $laserResult.Points.Count -ge 4) {
                    $displayPath = $laserPath
                    $laserPoints = @($laserResult.Points)
                }
            }

            $prepared.Add([pscustomobject]@{
                Path = $displayPath
                CachePath = $cachePath
                SourcePath = $candidate.Path
                Name = $candidate.Name
                Frames = @()
                LaserPoints = $laserPoints
                LaserWidth = $laserWidth
                LaserHeight = $laserHeight
            }) | Out-Null
        } catch {
            if ([string]::IsNullOrWhiteSpace($firstError)) {
                $firstError = $_.Exception.Message
            }
        }
    }

    # Prefer a four-marker template. Older pictures with two markers still support eye lasers.
    $templateImage = $null
    foreach ($image in $prepared) {
        if ($image.LaserWidth -le 0 -or $image.LaserHeight -le 0) { continue }
        if ($image.LaserPoints.Count -ge 8) {
            $templateImage = $image
            break
        }
        if ($null -eq $templateImage -and $image.LaserPoints.Count -ge 4) {
            $templateImage = $image
        }
    }

    $script:LaserTemplatePoints = @()
    if ($null -ne $templateImage) {
        $templatePoints = @($templateImage.LaserPoints)
        $templateWidth = [double]$templateImage.LaserWidth
        $templateHeight = [double]$templateImage.LaserHeight
        $script:LaserTemplatePoints = for ($i = 0; $i -lt $templatePoints.Count; $i += 2) {
            $templatePoints[$i] / $templateWidth
            $templatePoints[$i + 1] / $templateHeight
        }

        foreach ($image in $prepared) {
            if ($image.LaserWidth -le 0 -or $image.LaserHeight -le 0) { continue }
            $image.LaserPoints = for ($i = 0; $i -lt $script:LaserTemplatePoints.Count; $i += 2) {
                [int][Math]::Round($script:LaserTemplatePoints[$i] * $image.LaserWidth)
                [int][Math]::Round($script:LaserTemplatePoints[$i + 1] * $image.LaserHeight)
            }
        }
    }

    $script:Images = $prepared.ToArray()
    $script:SlideshowItems = @()
    $script:CurrentFrameIndex = -1
    $script:NativeSlideshowActive = $false
    $script:LastError = $firstError

    if ($Preview) { return }

    if ($script:Images.Count -eq 0) {
        $script:CurrentIndex = -1
        Update-TrayState
        return
    }

    $startIndex = 0
    if (-not [string]::IsNullOrWhiteSpace($oldSourcePath)) {
        for ($i = 0; $i -lt $script:Images.Count; $i++) {
            if ([string]::Equals($script:Images[$i].SourcePath, $oldSourcePath, [System.StringComparison]::OrdinalIgnoreCase)) {
                $startIndex = $i
                break
            }
        }
    }

    try {
        Set-NativeSlideshow -StartSourceIndex $startIndex | Out-Null
        $script:LastError = ''
    } catch {
        $script:LastError = $_.Exception.Message
        $fallbackPath = $script:Images[$startIndex].Path
        if ($script:SlideshowItems.Count -gt 0) {
            $fallbackPath = $script:SlideshowItems[0].Path
        }
        try {
            if ([WallpaperRotator.WallpaperApi]::TrySet($fallbackPath)) {
                $script:CurrentIndex = $startIndex
                if ($script:SlideshowItems.Count -gt 0) { $script:CurrentFrameIndex = 0 }
            }
        } catch {
            $script:LastError = $script:LastError + ' ' + $_.Exception.Message
        }
    }

    Update-TrayState
}

function Get-CurrentImageItem {
    if ($script:Images.Count -eq 0) { return $null }
    if ($script:CurrentFrameIndex -ge 0 -and $script:CurrentFrameIndex -lt $script:SlideshowItems.Count) {
        $sourceIndex = [int]$script:SlideshowItems[$script:CurrentFrameIndex].SourceIndex
        if ($sourceIndex -ge 0 -and $sourceIndex -lt $script:Images.Count) {
            return $script:Images[$sourceIndex]
        }
    }
    if ($script:CurrentIndex -ge 0 -and $script:CurrentIndex -lt $script:Images.Count) {
        return $script:Images[$script:CurrentIndex]
    }
    return $null
}

function Ensure-LaserOverlay {
    param($ImageItem)

    if (-not $script:LaserEnabled -or $script:ExitRequested -or $script:LaserOverlayFailed) {
        return $false
    }

    if ($null -eq $ImageItem -or $null -eq $ImageItem.LaserPoints -or $ImageItem.LaserPoints.Count -lt 4) {
        if ($null -ne $script:LaserOverlay) { $script:LaserOverlay.Hide() }
        return $false
    }

    try {
        if ($null -eq $script:LaserOverlay) {
            $script:LaserOverlay = [WallpaperRotator.LaserOverlay]::new()
            $script:LaserOverlay.Add_AnimationFailed({
                param($overlay, $eventArgs)
                Set-LaserOverlayError ('镭射眼动画更新失败：' + $overlay.AnimationError.Message)
            })
            $script:LaserOverlaySourcePath = ''
        }

        if (-not [string]::Equals($script:LaserOverlaySourcePath, $ImageItem.SourcePath, [System.StringComparison]::OrdinalIgnoreCase)) {
            # Query the active desktop position (Center/Tile/Stretch/Fit/Fill/Span)
            # instead of inferring it from the legacy wallpaper-style registry value.
            $wallpaperStyle = [WallpaperRotator.DesktopSlideshow]::GetWallpaperPosition()
            $script:LaserOverlay.Configure(
                [int]$ImageItem.LaserWidth,
                [int]$ImageItem.LaserHeight,
                $wallpaperStyle,
                [int[]]$ImageItem.LaserPoints)
            $script:LaserOverlaySourcePath = $ImageItem.SourcePath
        }
        return $true
    } catch {
        Set-LaserOverlayError ('镭射眼动画不可用：' + $_.Exception.Message)
        return $false
    }
}

function Set-LaserOverlayError {
    param([string]$Message)

    $script:LaserOverlayFailed = $true
    $script:LastError = $Message
    try {
        if ($null -ne $script:LaserOverlay) { $script:LaserOverlay.Dispose() }
    } catch { }
    $script:LaserOverlay = $null
    Update-TrayState
}

function Sync-LaserOverlay {
    $image = Get-CurrentImageItem
    if (Ensure-LaserOverlay -ImageItem $image) {
        $script:LaserOverlay.StartAnimation(
            $script:IsPaused, $script:LaserColorEnabled, $script:SprayEnabled, $script:SimultaneousLasers)
    }
}

function Show-NextImage {
    param(
        [int]$Direction = 1,
        [switch]$WholeImage
    )

    if ($script:Images.Count -eq 0) { return $false }
    $totalFrames = $script:SlideshowItems.Count
    if ($totalFrames -eq 0 -or $script:CurrentFrameIndex -lt 0) { return $false }

    $stepCount = 1
    if ($WholeImage) {
        $frameCount = [Math]::Max(1, [int]$script:SlideshowItems[$script:CurrentFrameIndex].FrameCount)
        $frameWithinImage = $script:CurrentFrameIndex % $frameCount
        if ($Direction -gt 0) {
            $stepCount = $frameCount - $frameWithinImage
        } else {
            $stepCount = $frameWithinImage + $frameCount
        }
    }

    if ($totalFrames -eq 1) {
        $script:CurrentFrameIndex = 0
        $script:CurrentIndex = $script:SlideshowItems[0].SourceIndex
        $script:LastError = ''
        Update-TrayState
        return $true
    }

    if ($script:NativeSlideshowActive) {
        $completed = 0
        try {
            for ($i = 0; $i -lt $stepCount; $i++) {
                if (-not [WallpaperRotator.DesktopSlideshow]::Advance($Direction -gt 0)) {
                    throw 'Windows 原生幻灯片切换失败。'
                }
                $completed++
                if ($i -lt $stepCount - 1) {
                    Start-Sleep -Milliseconds 30
                }
            }

            $script:CurrentFrameIndex = (($script:CurrentFrameIndex + $Direction * $stepCount) % $totalFrames + $totalFrames) % $totalFrames
            $script:CurrentIndex = $script:SlideshowItems[$script:CurrentFrameIndex].SourceIndex
            $script:LastError = ''
            Update-TrayState
            return $true
        } catch {
            $advanceError = $_.Exception.Message

            # Some Windows builds do not implement backward AdvanceSlideshow.
            # Rebuilding at the previous image preserves the requested control
            # instead of leaving the tray button ineffective.
            if ($Direction -lt 0 -and $WholeImage) {
                $targetFrameIndex = (($script:CurrentFrameIndex + $Direction * $stepCount) % $totalFrames + $totalFrames) % $totalFrames
                $targetSourceIndex = $script:SlideshowItems[$targetFrameIndex].SourceIndex
                try {
                    Set-NativeSlideshow -StartSourceIndex $targetSourceIndex | Out-Null
                    $script:LastError = ''
                    Update-TrayState
                    return $true
                } catch {
                    $advanceError = $advanceError + ' ' + $_.Exception.Message
                }
            }

            if ($completed -gt 0) {
                $script:CurrentFrameIndex = (($script:CurrentFrameIndex + $Direction * $completed) % $totalFrames + $totalFrames) % $totalFrames
                $script:CurrentIndex = $script:SlideshowItems[$script:CurrentFrameIndex].SourceIndex
            }
            $script:LastError = $advanceError
            Update-TrayState
            return $false
        }
    }

    $nextFrameIndex = (($script:CurrentFrameIndex + $Direction * $stepCount) % $totalFrames + $totalFrames) % $totalFrames
    try {
        $nextPath = $script:SlideshowItems[$nextFrameIndex].Path
        if (-not [WallpaperRotator.WallpaperApi]::TrySet($nextPath)) {
            $code = [System.Runtime.InteropServices.Marshal]::GetLastWin32Error()
            throw ('Windows 拒绝设置壁纸（错误代码 {0}）。' -f $code)
        }

        $script:CurrentFrameIndex = $nextFrameIndex
        $script:CurrentIndex = $script:SlideshowItems[$nextFrameIndex].SourceIndex
        $script:LastError = ''
        Update-TrayState
        return $true
    } catch {
        $script:LastError = $_.Exception.Message
        Update-TrayState
        return $false
    }
}
function Set-Paused {
    param([bool]$Value)
    $script:IsPaused = $Value
    Update-TrayState
}

function Restart-RotationTimer {
    if ($null -eq $script:Timer -or $script:IsPaused) { return }
    $script:Timer.Stop()
    Update-TimerInterval
    $script:Timer.Start()
}

function Set-DynamicColor {
    param([bool]$Value)

    if ($script:DynamicColorEnabled -eq $Value) {
        Update-TrayState
        return
    }

    $currentSourceIndex = $script:CurrentIndex
    $script:DynamicColorEnabled = $Value
    Save-Settings

    if ($script:Images.Count -gt 0) {
        if ($null -ne $script:StatusItem) {
            if ($Value) {
                $script:StatusItem.Text = '正在生成动态色彩...'
            } else {
                $script:StatusItem.Text = '正在关闭动态色彩...'
            }
        }
        try { [System.Windows.Forms.Application]::DoEvents() } catch { }

        try {
            Set-NativeSlideshow -StartSourceIndex $currentSourceIndex | Out-Null
            $script:LastError = ''
        } catch {
            $script:LastError = $_.Exception.Message
            if ($script:SlideshowItems.Count -gt 0) {
                try {
                    if ([WallpaperRotator.WallpaperApi]::TrySet($script:SlideshowItems[0].Path)) {
                        $script:CurrentIndex = $script:SlideshowItems[0].SourceIndex
                        $script:CurrentFrameIndex = 0
                    }
                } catch {
                    $script:LastError = $script:LastError + ' ' + $_.Exception.Message
                }
            }
        }
    }

    Update-TimerInterval
    Restart-RotationTimer
    Update-TrayState
}

function Toggle-DynamicColor {
    Set-DynamicColor (-not $script:DynamicColorEnabled)
}

function Set-LaserEnabled {
    param([bool]$Value)

    if ($script:LaserEnabled -eq $Value) {
        Update-TrayState
        return
    }

    $script:LaserEnabled = $Value
    Save-Settings

    if (-not $Value) {
        try {
            if ($null -ne $script:LaserOverlay) {
                $script:LaserOverlay.Hide()
                $script:LaserOverlay.Dispose()
            }
        } catch { }
        $script:LaserOverlay = $null
        $script:LaserOverlaySourcePath = ''
    } else {
        $script:LaserOverlayFailed = $false
    }

    Update-TrayState
}

function Toggle-LaserEnabled {
    Set-LaserEnabled (-not $script:LaserEnabled)
}

function Show-UiError {
    param([string]$Message)
    [System.Windows.Forms.MessageBox]::Show(
        $Message,
        $script:AppName,
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Error
    ) | Out-Null
}

function Get-AppIcon {
    $iconPath = Join-Path $script:AppRoot 'assets\wallpaper.ico'
    if (Test-Path -LiteralPath $iconPath -PathType Leaf) {
        $script:AppIcon = New-Object System.Drawing.Icon($iconPath)
        $script:OwnsIcon = $true
        return $script:AppIcon
    }

    return [System.Drawing.SystemIcons]::Application
}

function Show-AlreadyRunning {
    $notice = New-Object System.Windows.Forms.NotifyIcon
    $noticeIcon = $null
    try {
        $iconPath = Join-Path $script:AppRoot 'assets\wallpaper.ico'
        if (Test-Path -LiteralPath $iconPath -PathType Leaf) {
            $noticeIcon = New-Object System.Drawing.Icon($iconPath)
            $notice.Icon = $noticeIcon
        } else {
            $notice.Icon = [System.Drawing.SystemIcons]::Information
        }

        $notice.Text = $script:AppName
        $notice.Visible = $true
        $notice.ShowBalloonTip(
            3000,
            $script:AppName,
            '程序已经在运行，请查看任务栏右侧的系统托盘。',
            [System.Windows.Forms.ToolTipIcon]::Info
        )
        Start-Sleep -Milliseconds 3500
    } finally {
        $notice.Visible = $false
        $notice.Dispose()
        if ($null -ne $noticeIcon) { $noticeIcon.Dispose() }
    }
}

function Open-AppFolder {
    Start-Process -FilePath 'explorer.exe' -ArgumentList ('"' + $script:ImageRoot + '"')
}

function Exit-Application {
    $script:ExitRequested = $true
    if ($null -ne $script:Timer) { $script:Timer.Stop() }
    Restore-OriginalDesktopState
    if ($null -ne $script:TrayIcon) { $script:TrayIcon.Visible = $false }
    if ($null -ne $script:Window) { $script:Window.Close() }
}

function Create-TrayIcon {
    $menu = New-Object System.Windows.Forms.ContextMenuStrip
    $menu.ShowImageMargin = $false
    $menu.ShowCheckMargin = $true

    $script:StatusItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '正在启动...'
    $script:StatusItem.Enabled = $false

    $script:PreviousItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '上一张'
    $script:NextItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '下一张'
    $script:PauseItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '暂停轮播'
    $script:DynamicColorItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '五颜六色（动态）：关'
    $script:DynamicColorItem.CheckOnClick = $false
    $script:LaserItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '镭射眼：关'
    $script:LaserItem.CheckOnClick = $false
    $script:LaserColorItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '镭射变色：关'
    $script:LaserColorItem.CheckOnClick = $false
    $script:SprayItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '喷气：开'
    $script:SimultaneousLasersItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '眼鼻同时镭射：关'
    $script:ReloadItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '重新加载图片'
    $script:OpenFolderItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '打开图片文件夹'
    $script:ExitItem = New-Object System.Windows.Forms.ToolStripMenuItem -ArgumentList '退出'

    $script:PreviousItem.Add_Click({
        Show-NextImage -Direction -1 -WholeImage | Out-Null
        Restart-RotationTimer
    })
    $script:NextItem.Add_Click({
        Show-NextImage -Direction 1 -WholeImage | Out-Null
        Restart-RotationTimer
    })
    $script:PauseItem.Add_Click({
        Set-Paused (-not $script:IsPaused)
    })
    $script:DynamicColorItem.Add_Click({
        Toggle-DynamicColor
    })
    $script:LaserItem.Add_Click({
        Toggle-LaserEnabled
    })
    $script:LaserColorItem.Add_Click({
        $script:LaserColorEnabled = -not $script:LaserColorEnabled
        Save-Settings
        Update-TrayState
    })
    $script:SprayItem.Add_Click({
        $script:SprayEnabled = -not $script:SprayEnabled
        Save-Settings
        Update-TrayState
    })
    $script:SimultaneousLasersItem.Add_Click({
        $script:SimultaneousLasers = -not $script:SimultaneousLasers
        Save-Settings
        Update-TrayState
    })
    $script:ReloadItem.Add_Click({
        try {
            Reload-Images
            Restart-RotationTimer
        } catch {
            Show-UiError $_.Exception.Message
        }
    })
    $script:OpenFolderItem.Add_Click({
        try { Open-AppFolder } catch { Show-UiError $_.Exception.Message }
    })
    $script:ExitItem.Add_Click({
        Exit-Application
    })

    [void]$menu.Items.Add($script:StatusItem)
    [void]$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    [void]$menu.Items.Add($script:PreviousItem)
    [void]$menu.Items.Add($script:NextItem)
    [void]$menu.Items.Add($script:PauseItem)
    [void]$menu.Items.Add($script:DynamicColorItem)
    [void]$menu.Items.Add($script:LaserItem)
    [void]$menu.Items.Add($script:LaserColorItem)
    [void]$menu.Items.Add($script:SprayItem)
    [void]$menu.Items.Add($script:SimultaneousLasersItem)
    [void]$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    [void]$menu.Items.Add($script:ReloadItem)
    [void]$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
    [void]$menu.Items.Add($script:OpenFolderItem)
    [void]$menu.Items.Add($script:ExitItem)
    $menu.Add_Opening({ Update-TrayState })

    $tray = New-Object System.Windows.Forms.NotifyIcon
    $tray.Text = $script:AppName
    $tray.ContextMenuStrip = $menu
    $tray.Icon = Get-AppIcon
    $tray.Visible = $true
    $tray.Add_MouseClick({
        param($sender, $eventArgs)
        if ($eventArgs.Button -eq [System.Windows.Forms.MouseButtons]::Left) {
            $script:ContextMenu.Show([System.Windows.Forms.Cursor]::Position)
        }
    })

    $script:ContextMenu = $menu
    $script:TrayIcon = $tray
    Update-TrayState
}

function Initialize-Window {
    $form = New-Object System.Windows.Forms.Form
    $form.Text = $script:AppName
    $form.ShowInTaskbar = $false
    $form.ShowIcon = $false
    $form.FormBorderStyle = [System.Windows.Forms.FormBorderStyle]::None
    $form.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
    $form.Location = New-Object System.Drawing.Point(-32000, -32000)
    $form.Size = New-Object System.Drawing.Size(1, 1)
    $form.Opacity = 0
    $form.Add_FormClosing({
        $script:ExitRequested = $true
        if ($null -ne $script:Timer) { $script:Timer.Stop() }
        Restore-OriginalDesktopState
        if ($null -ne $script:TrayIcon) { $script:TrayIcon.Visible = $false }
    })
    $script:Window = $form
}

function Initialize-Timer {
    $timer = New-Object System.Windows.Forms.Timer
    $timer.Interval = $script:TickMilliseconds
    $timer.Add_Tick({
        if ($script:ExitRequested -or $script:IsPaused) { return }

        try {
            if ($script:Images.Count -eq 0) {
                Reload-Images
                return
            }

            Show-NextImage -Direction 1 | Out-Null
        } catch {
            $script:LastError = $_.Exception.Message
            Update-TrayState
        }
    })
    $script:Timer = $timer
}

function Cleanup-App {
    if ($script:CleanedUp) { return }
    $script:CleanedUp = $true

    try {
        if ($null -ne $script:Timer) {
            $script:Timer.Stop()
            $script:Timer.Dispose()
        }
    } catch { }

    try {
        if ($null -ne $script:LaserOverlay) {
            $script:LaserOverlay.Hide()
            $script:LaserOverlay.Dispose()
        }
    } catch { }
    $script:LaserOverlay = $null
    $script:NativeSlideshowActive = $false
    if (-not $Preview) {
        Restore-OriginalDesktopState
        Unregister-AppExitHandlers
    }

    try {
        if ($null -ne $script:TrayIcon) {
            $script:TrayIcon.Visible = $false
            $script:TrayIcon.ContextMenuStrip = $null
            $script:TrayIcon.Dispose()
        }
    } catch { }

    try {
        if ($null -ne $script:ContextMenu) { $script:ContextMenu.Dispose() }
    } catch { }

    try {
        if ($null -ne $script:Window) { $script:Window.Dispose() }
    } catch { }

    try {
        if ($script:OwnsIcon -and $null -ne $script:AppIcon) { $script:AppIcon.Dispose() }
    } catch { }

    try {
        if ($script:OwnsMutex -and $null -ne $script:Mutex) { $script:Mutex.ReleaseMutex() }
    } catch { }

    try {
        if ($null -ne $script:Mutex) { $script:Mutex.Dispose() }
    } catch { }
}

function Set-PreviewFrames {
    param([int]$SourceIndex = -1)

    $items = @(Build-SlideshowItems)
    $frames = foreach ($item in $items) {
        $frame = [WallpaperRotator.WallpaperPreview+Frame]::new()
        $frame.Path = $item.Path
        $frame.SourceIndex = $item.SourceIndex
        $frame.Points = [int[]]$script:Images[$item.SourceIndex].LaserPoints
        $frame
    }
    $interval = [Math]::Max(250, [int][Math]::Floor($script:TickMilliseconds / $items[0].FrameCount))
    $script:Window.SetFrames([WallpaperRotator.WallpaperPreview+Frame[]]$frames, $interval, $SourceIndex)
    Update-CacheRetention -Playlist $items
}

function Start-WallpaperPreview {
    Reload-Images
    if ($script:Images.Count -eq 0) {
        if ($script:LastError) { throw $script:LastError }
        throw '文件夹里没有可预览的图片。'
    }

    $items = @(Build-SlideshowItems)
    $frames = foreach ($item in $items) {
        $frame = [WallpaperRotator.WallpaperPreview+Frame]::new()
        $frame.Path = $item.Path
        $frame.SourceIndex = $item.SourceIndex
        $frame.Points = [int[]]$script:Images[$item.SourceIndex].LaserPoints
        $frame
    }
    $interval = [Math]::Max(250, [int][Math]::Floor($script:TickMilliseconds / $items[0].FrameCount))
    $script:Window = [WallpaperRotator.WallpaperPreview]::new(
        [WallpaperRotator.WallpaperPreview+Frame[]]$frames, $interval, $script:DynamicColorEnabled,
        $script:LaserEnabled, $script:LaserColorEnabled, $script:SprayEnabled, $script:SimultaneousLasers)
    $script:Window.Text = '壁纸轮播 · 实时预览'
    $script:Window.Icon = Get-AppIcon
    $script:Window.Add_OptionsChanged({
        param($preview, $eventArgs)
        $dynamicColorChanged = $script:DynamicColorEnabled -ne [bool]$preview.DynamicColorEnabled
        $script:DynamicColorEnabled = [bool]$preview.DynamicColorEnabled
        $script:LaserEnabled = [bool]$preview.LaserEnabled
        $script:LaserColorEnabled = [bool]$preview.LaserColorEnabled
        $script:SprayEnabled = [bool]$preview.SprayEnabled
        $script:SimultaneousLasers = [bool]$preview.SimultaneousLasers
        Save-Settings
        if ($dynamicColorChanged) {
            Set-PreviewFrames -SourceIndex $preview.CurrentSourceIndex
        }
    })
    Update-CacheRetention -Playlist $items
    [System.Windows.Forms.Application]::Run($script:Window)
}

function Start-WallpaperRotator {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $identityBytes = [System.Text.Encoding]::UTF8.GetBytes($script:AppRoot.ToLowerInvariant())
        $identityHash = [System.BitConverter]::ToString($sha.ComputeHash($identityBytes)).Replace('-', '')
    } finally {
        $sha.Dispose()
    }
    $mutexName = 'Local\WallpaperRotator_' + $identityHash.Substring(0, 20)
    if ($Preview) { $mutexName += '_Preview' }

    $created = $false
    $script:Mutex = [System.Threading.Mutex]::new($true, $mutexName, [ref]$created)
    $script:OwnsMutex = $created

    if (-not $created) {
        if (-not $Preview) { Show-AlreadyRunning }
        return
    }

    Initialize-CacheDirectories -ProjectId $identityHash.Substring(0, 20)
    Load-Settings
    if ($Preview) {
        Start-WallpaperPreview
        return
    }

    Recover-PreviousDesktopState
    $script:OriginalDesktopState = Get-DesktopWallpaperState
    $script:OriginalStateRestored = $false
    Save-SessionState
    Register-AppExitHandlers

    Initialize-Window
    Create-TrayIcon
    Reload-Images

    Initialize-Timer
    Update-TimerInterval
    $script:Timer.Start()
    [System.Windows.Forms.Application]::Run($script:Window)
}

try {
    Start-WallpaperRotator
} catch {
    try { Show-UiError $_.Exception.Message } catch { }
} finally {
    Cleanup-App
}
