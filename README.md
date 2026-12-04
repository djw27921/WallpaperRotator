# 图片壁纸轮播 · 双眼镭射旧版

一个 Windows 托盘小工具。按文件名顺序轮播桌面壁纸，默认每 10 秒换一张，支持动态变色和红点镭射。附带三张原始壁纸。

![双眼镭射预览](docs/preview/eye-lasers.png)

## 下载和使用

1. 按下文从源码构建 `WallpaperRotator-v0.9.1-windows.zip`，解压整个压缩包。
2. 双击 `启动壁纸轮播.exe`。在 Windows 系统托盘中点击蓝色循环图标，即可切换图片、暂停、调整特效或退出。
3. 添加或替换壁纸时，把图片放到 `images`，然后在托盘菜单点 **重新加载图片**。正常退出会恢复启动前的壁纸。

适用于带有 Windows PowerShell 5.1 的 Windows 10 和 Windows 11。常见的 PNG、JPEG、BMP、GIF 和 TIFF 可直接读取。系统解码不了的格式可尝试用已安装的 FFmpeg 转换。

## 实时预览

想在窗口里先看效果，可以在解压目录打开 PowerShell，执行下面的命令。预览窗口不会更改桌面壁纸。

```powershell
& '.\启动壁纸轮播.exe' --preview
```

## 自定义特效

- 托盘菜单可控制动态色彩、镭射和镭射变色。开关保存在 `app/settings.json`。
- 程序逐张扫描图片。每个由纯色 `#ED1C24` 像素组成的独立红点（包括单像素红点）都会在中心生成一束镭射，图片和标记保持原样。没有红点的图片只播放壁纸。添加标记时建议使用 PNG，以保留精确色值。
- 图片按自然顺序排列，例如 `1.png`、`2.png`、`10.png`。可在 `app/WallpaperRotator.ps1` 中修改 `$script:TickMilliseconds` 调整换图间隔。

## 从源码构建

在仓库根目录运行以下命令。脚本使用 Windows 自带的 .NET Framework 编译启动器，生成的 ZIP 位于 `dist/`，包含启动器、源码、图片和预览素材。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-Release.ps1
```

## 授权

源码、附带的图片和预览素材采用 MIT-0 授权。可以自由使用、修改和再发布，无需署名。详见 [LICENSE](LICENSE)。
