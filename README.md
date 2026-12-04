# 图片壁纸轮播

一个 Windows 托盘小工具。按文件名顺序轮播桌面壁纸，默认每 10 秒换一张，支持动态变色、镭射和喷气。附带三张原始壁纸，可以直接启动。

![实时效果预览](docs/preview/preview-phases.png)

## 下载和使用

1. 从 GitHub 的 **Releases** 下载 `WallpaperRotator-v1.0.0-windows.zip`，解压整个压缩包。
2. 双击 `启动壁纸轮播.exe`。在 Windows 系统托盘中点击蓝色循环图标，即可切换图片、暂停、调整特效或退出。
3. 添加或替换壁纸时，把图片放到 `images`，然后在托盘菜单点 **重新加载图片**。正常退出会恢复启动前的壁纸。

适用于带有 Windows PowerShell 5.1 的 Windows 10 和 Windows 11。常见的 PNG、JPEG、BMP、GIF 和 TIFF 可直接读取。系统解码不了的格式可尝试用已安装的 FFmpeg 转换。

## 实时预览

想在窗口里先看效果，可以在解压目录打开 PowerShell，执行下面的命令。预览窗口不会更改桌面壁纸。

```powershell
& '.\启动壁纸轮播.exe' --preview
```

预览窗口上方可以即时切换动态色彩、镭射、镭射变色、喷气和眼鼻同时镭射。选择会保存到 `app/settings.json`，托盘版下次启动时也会采用这些设置。

## 自定义特效

- 托盘菜单可控制动态色彩、镭射变色、喷气，以及眼鼻同时镭射或交替镭射。开关保存在 `app/settings.json`。
- `images/1.png` 上的四个 `#ED1C24` 标记提供特效点位。上排是双眼，下排是双鼻孔，其余图片会按比例套用点位。
- 每束镭射都会平滑随机扫向画面四周的边缘，方向覆盖完整 360°。
- 图片按自然顺序排列，例如 `1.png`、`2.png`、`10.png`。可在 `app/WallpaperRotator.ps1` 中修改 `$script:TickMilliseconds` 调整换图间隔。

## 从源码构建

在仓库根目录运行以下命令。脚本使用 Windows 自带的 .NET Framework 编译启动器，生成的 ZIP 位于 `dist/`，包含启动器、源码、图片和预览素材。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Release.ps1
```

## 授权

源码、附带的图片和预览素材采用 MIT-0 授权。可以自由使用、修改和再发布，无需署名。详见 [LICENSE](LICENSE)。
