using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Accessibility;

namespace WallpaperRotator
{
    public static class Native
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SystemParametersInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SystemParametersInfo(uint action, uint param, string value, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetProcessDPIAware();

        public static void EnableHighDpiAwareness()
        {
            try
            {
                // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
                if (SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    return;
            }
            catch { }

            try { SetProcessDPIAware(); }
            catch { }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        internal static extern int SHParseDisplayName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszName,
            IntPtr pbc,
            out IntPtr ppidl,
            uint sfgaoIn,
            out uint psfgaoOut);

        [DllImport("shell32.dll", PreserveSig = true)]
        internal static extern int SHCreateShellItemArrayFromIDLists(
            uint cidl,
            [MarshalAs(UnmanagedType.LPArray)] IntPtr[] ppidl,
            out IShellItemArray ppsiItemArray);
    }

    public static class WallpaperApi
    {
        public static bool TrySet(string path)
        {
            if (String.IsNullOrWhiteSpace(path))
                return false;

            const uint SetDeskWallpaper = 0x0014;
            const uint UpdateIniFile = 0x0001;
            const uint SendChange = 0x0002;
            return Native.SystemParametersInfo(SetDeskWallpaper, 0, path, UpdateIniFile | SendChange);
        }
    }

    [Flags]
    internal enum DesktopSlideshowOptions : uint
    {
        ShuffleImages = 0x1
    }

    internal enum DesktopSlideshowDirection
    {
        Forward = 0,
        Backward = 1
    }

    [ComImport]
    [Guid("B63EA76D-1F85-456F-A19C-48159EFA858B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppvOut);
        [PreserveSig] int GetPropertyStore(uint flags, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int SetProperty(IntPtr key, IntPtr pv);
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemAt(uint index, out IShellItem item);
        [PreserveSig] int EnumItems(out IntPtr enumShellItems);
    }

    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppvOut);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint sigdnName, out IntPtr pszName);
        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint attributes);
        [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDesktopWallpaper
    {
        [PreserveSig] int SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] out string wallpaper);
        [PreserveSig] int GetMonitorDevicePathAt(uint monitorIndex, [MarshalAs(UnmanagedType.LPWStr)] out string monitorID);
        [PreserveSig] int GetMonitorDevicePathCount(out uint count);
        [PreserveSig] int GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID, out RECT displayRect);
        [PreserveSig] int SetBackgroundColor(uint color);
        [PreserveSig] int GetBackgroundColor(out uint color);
        [PreserveSig] int SetPosition(uint position);
        [PreserveSig] int GetPosition(out uint position);
        [PreserveSig] int SetSlideshow(IShellItemArray items);
        [PreserveSig] int GetSlideshow(out IShellItemArray items);
        [PreserveSig] int SetSlideshowOptions(DesktopSlideshowOptions options, uint slideshowTick);
        [PreserveSig] int GetSlideshowOptions(out DesktopSlideshowOptions options, out uint slideshowTick);
        [PreserveSig] int AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string monitorID, DesktopSlideshowDirection direction);
        [PreserveSig] int GetStatus(out uint state);
        [PreserveSig] int Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    public sealed class MarkerPreparationResult
    {
        public int[] Points { get; set; }
        public bool Prepared { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    public static class ImageEffects
    {
        public static bool CreateHueFrame(string sourcePath, string destinationPath, int hueDegrees)
        {
            using (Image source = Image.FromFile(sourcePath))
            using (Bitmap output = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb))
            using (Graphics graphics = Graphics.FromImage(output))
            {
                graphics.Clear(Color.White);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.CompositingQuality = CompositingQuality.HighQuality;
                graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                graphics.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height));

                BitmapData data = output.LockBits(
                    new Rectangle(0, 0, output.Width, output.Height),
                    ImageLockMode.ReadWrite,
                    PixelFormat.Format24bppRgb);
                try
                {
                    int stride = data.Stride;
                    byte[] pixels = new byte[stride * output.Height];
                    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

                    for (int y = 0; y < output.Height; y++)
                    {
                        int row = y * stride;
                        for (int x = 0; x < output.Width; x++)
                        {
                            int index = row + x * 3;
                            byte blue = pixels[index];
                            byte green = pixels[index + 1];
                            byte red = pixels[index + 2];

                            double sourceHue;
                            double sourceSaturation;
                            double lightness;
                            RgbToHsl(red, green, blue, out sourceHue, out sourceSaturation, out lightness);

                            // Recolor by lightness instead of painting an opaque hue layer.
                            // This keeps faces, hair, clothing folds and other details intact.
                            double midtone = Math.Max(0.0, 1.0 - Math.Abs(2.0 * lightness - 1.0));
                            double targetSaturation = Math.Max(sourceSaturation * 0.65, 0.62 * midtone);

                            int hueRed, hueGreen, hueBlue;
                            HslToRgb(hueDegrees, targetSaturation, lightness, out hueRed, out hueGreen, out hueBlue);

                            const double colorWeight = 0.93;
                            pixels[index] = ClampToByte(blue * (1.0 - colorWeight) + hueBlue * colorWeight);
                            pixels[index + 1] = ClampToByte(green * (1.0 - colorWeight) + hueGreen * colorWeight);
                            pixels[index + 2] = ClampToByte(red * (1.0 - colorWeight) + hueRed * colorWeight);
                        }
                    }

                    Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                }
                finally
                {
                    output.UnlockBits(data);
                }

                if (File.Exists(destinationPath))
                    File.Delete(destinationPath);

                ImageCodecInfo jpegCodec = null;
                foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageEncoders())
                {
                    if (codec.FormatID == ImageFormat.Jpeg.Guid)
                    {
                        jpegCodec = codec;
                        break;
                    }
                }

                if (jpegCodec == null)
                    throw new InvalidOperationException("找不到 JPEG 编码器。");

                using (EncoderParameters parameters = new EncoderParameters(1))
                {
                    parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 92L);
                    output.Save(destinationPath, jpegCodec, parameters);
                }
            }

            return File.Exists(destinationPath);
        }

        public static MarkerPreparationResult PrepareLaserImage(
            string sourcePath,
            string destinationPath,
            int markerRed,
            int markerGreen,
            int markerBlue,
            int tolerance,
            int minimumPixels)
        {
            MarkerPreparationResult result = new MarkerPreparationResult();
            result.Points = new int[0];
            result.Prepared = false;

            using (Image source = Image.FromFile(sourcePath))
            using (Bitmap output = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb))
            using (Graphics graphics = Graphics.FromImage(output))
            {
                result.Width = source.Width;
                result.Height = source.Height;
                graphics.Clear(Color.White);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height));

                BitmapData data = output.LockBits(
                    new Rectangle(0, 0, output.Width, output.Height),
                    ImageLockMode.ReadWrite,
                    PixelFormat.Format24bppRgb);
                try
                {
                    int stride = data.Stride;
                    byte[] pixels = new byte[stride * output.Height];
                    Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

                    var points = new System.Collections.Generic.List<PointF>();
                    var counts = new System.Collections.Generic.List<int>();
                    for (int y = 0; y < output.Height; y++)
                    {
                        int row = y * stride;
                        for (int x = 0; x < output.Width; x++)
                        {
                            int index = row + x * 3;
                            int blue = pixels[index];
                            int green = pixels[index + 1];
                            int red = pixels[index + 2];
                            if (Math.Abs(red - markerRed) <= tolerance &&
                                Math.Abs(green - markerGreen) <= tolerance &&
                                Math.Abs(blue - markerBlue) <= tolerance)
                            {
                                int cluster = -1;
                                for (int i = 0; i < points.Count; i++)
                                {
                                    float dx = points[i].X - x;
                                    float dy = points[i].Y - y;
                                    if (dx * dx + dy * dy <= 64f)
                                    {
                                        cluster = i;
                                        break;
                                    }
                                }

                                if (cluster < 0)
                                {
                                    points.Add(new PointF(x, y));
                                    counts.Add(1);
                                }
                                else
                                {
                                    int count = counts[cluster] + 1;
                                    points[cluster] = new PointF(
                                        (points[cluster].X * counts[cluster] + x) / count,
                                        (points[cluster].Y * counts[cluster] + y) / count);
                                    counts[cluster] = count;
                                }
                            }
                        }
                    }

                    var centers = new System.Collections.Generic.List<PointF>();
                    for (int i = 0; i < points.Count; i++)
                    {
                        if (counts[i] >= minimumPixels)
                            centers.Add(points[i]);
                    }

                    if (centers.Count >= 2)
                    {
                        for (int markerIndex = 0; markerIndex < centers.Count; markerIndex++)
                        {
                            PointF center = centers[markerIndex];
                            double sumBlue = 0, sumGreen = 0, sumRed = 0;
                            int samples = 0;
                            for (int angle = 0; angle < 360; angle += 20)
                            {
                                double radians = angle * Math.PI / 180.0;
                                int sx = (int)Math.Round(center.X + Math.Cos(radians) * 8.0);
                                int sy = (int)Math.Round(center.Y + Math.Sin(radians) * 8.0);
                                if (sx < 0 || sy < 0 || sx >= output.Width || sy >= output.Height)
                                    continue;
                                int sampleIndex = sy * stride + sx * 3;
                                sumBlue += pixels[sampleIndex];
                                sumGreen += pixels[sampleIndex + 1];
                                sumRed += pixels[sampleIndex + 2];
                                samples++;
                            }

                            if (samples == 0)
                                continue;

                            byte fillBlue = (byte)Math.Round(sumBlue / samples);
                            byte fillGreen = (byte)Math.Round(sumGreen / samples);
                            byte fillRed = (byte)Math.Round(sumRed / samples);
                            int radius = 5;
                            for (int dy = -radius; dy <= radius; dy++)
                            {
                                for (int dx = -radius; dx <= radius; dx++)
                                {
                                    double distance = Math.Sqrt(dx * dx + dy * dy);
                                    if (distance > radius)
                                        continue;
                                    int px = (int)Math.Round(center.X + dx);
                                    int py = (int)Math.Round(center.Y + dy);
                                    if (px < 0 || py < 0 || px >= output.Width || py >= output.Height)
                                        continue;

                                    double mix = distance <= 3.0 ? 1.0 : (radius - distance) / 2.0;
                                    int pixelIndex = py * stride + px * 3;
                                    pixels[pixelIndex] = ClampToByte(pixels[pixelIndex] * (1.0 - mix) + fillBlue * mix);
                                    pixels[pixelIndex + 1] = ClampToByte(pixels[pixelIndex + 1] * (1.0 - mix) + fillGreen * mix);
                                    pixels[pixelIndex + 2] = ClampToByte(pixels[pixelIndex + 2] * (1.0 - mix) + fillRed * mix);
                                }
                            }
                        }

                        int pointCount = centers.Count == 4 ? 4 : 2;
                        for (int i = 0; i < pointCount; i += 2)
                        {
                            if (centers[i].X > centers[i + 1].X)
                            {
                                PointF first = centers[i];
                                centers[i] = centers[i + 1];
                                centers[i + 1] = first;
                            }
                        }
                        int[] flattened = new int[pointCount * 2];
                        for (int i = 0; i < pointCount; i++)
                        {
                            flattened[i * 2] = (int)Math.Round(centers[i].X);
                            flattened[i * 2 + 1] = (int)Math.Round(centers[i].Y);
                        }
                        result.Points = flattened;
                        result.Prepared = true;

                        Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                    }
                }
                finally
                {
                    output.UnlockBits(data);
                }

                if (result.Prepared)
                {
                    if (File.Exists(destinationPath))
                        File.Delete(destinationPath);
                    output.Save(destinationPath, ImageFormat.Png);
                }
            }

            return result;
        }

        private static byte ClampToByte(double value)
        {
            if (value <= 0) return 0;
            if (value >= 255) return 255;
            return (byte)Math.Round(value);
        }

        internal static void RgbToHsl(int red, int green, int blue, out double hue, out double saturation, out double lightness)
        {
            double r = red / 255.0;
            double g = green / 255.0;
            double b = blue / 255.0;
            double max = Math.Max(r, Math.Max(g, b));
            double min = Math.Min(r, Math.Min(g, b));
            double delta = max - min;
            lightness = (max + min) / 2.0;
            hue = 0;
            saturation = 0;

            if (delta <= 0.000001)
                return;

            saturation = delta / (1.0 - Math.Abs(2.0 * lightness - 1.0));
            if (max == r)
                hue = 60.0 * (((g - b) / delta) % 6.0);
            else if (max == g)
                hue = 60.0 * (((b - r) / delta) + 2.0);
            else
                hue = 60.0 * (((r - g) / delta) + 4.0);
            if (hue < 0) hue += 360.0;
        }

        internal static void HslToRgb(double hue, double saturation, double lightness, out int red, out int green, out int blue)
        {
            double h = (hue % 360.0 + 360.0) % 360.0;
            double c = (1.0 - Math.Abs(2.0 * lightness - 1.0)) * saturation;
            double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
            double m = lightness - c / 2.0;
            double r = 0, g = 0, b = 0;

            if (h < 60) { r = c; g = x; }
            else if (h < 120) { r = x; g = c; }
            else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; }
            else if (h < 300) { r = x; b = c; }
            else { r = c; b = x; }

            red = ClampToByte((r + m) * 255.0);
            green = ClampToByte((g + m) * 255.0);
            blue = ClampToByte((b + m) * 255.0);
        }
    }
    internal sealed class LaserScene : IDisposable
    {
        internal const int FrameMilliseconds = 40;
        private const int CycleMilliseconds = 4800;
        private const int PairMilliseconds = CycleMilliseconds / 2;
        private const int CrossfadeHalfMilliseconds = 80;
        private const int BeamTrailMilliseconds = 76;
        private const int SweepTargetMilliseconds = 200;
        private const float EarJetLength = 425f;
        private const float NoseJetLength = 310f;
        private static readonly Color Red = Color.FromArgb(237, 28, 36);
        private static readonly Color BeamCore = Color.FromArgb(255, 244, 234);
        private static readonly Color Vapor = Color.FromArgb(232, 246, 255);
        private static readonly Color WarmVapor = Color.FromArgb(255, 197, 181);
        private static readonly Color[] LaserColors = BuildLaserColors();
        private static readonly float[] VaporSpread = BuildVaporSpread();

        private readonly uint _sweepSeed = unchecked((uint)Guid.NewGuid().GetHashCode());
        private readonly PointF[] _eyes = new PointF[2];
        private readonly PointF[] _nostrils = new PointF[2];
        private readonly PointF[] _ears = new PointF[2];
        private readonly PointF[] _beamEnds = new PointF[4];
        private readonly PointF[] _trailEnds = new PointF[4];
        private readonly GraphicsPath _circle = new GraphicsPath();
        private readonly PathGradientBrush _glow;
        private readonly SolidBrush _core = new SolidBrush(Color.White);
        private readonly Pen _pen = new Pen(Color.White);
        private readonly Bitmap[] _vaporSprites = BuildVaporSprites(Vapor);
        private readonly Bitmap[] _warmVaporSprites = BuildVaporSprites(WarmVapor);
        private Rectangle _screen;
        private float _scale;
        private bool _hasNostrils;
        private int _phase;
        private float _eyeBeam;
        private float _noseBeam;
        private float _earPuff;
        private float _nosePuff;
        private float _earPuffPower;
        private float _nosePuffPower;
        private Color _laserColor;

        public LaserScene()
        {
            _circle.AddEllipse(-1, -1, 2, 2);
            _glow = new PathGradientBrush(_circle);
            _glow.SurroundColors = new[] { Color.Transparent };
            _pen.StartCap = _pen.EndCap = LineCap.Round;
        }

        internal void Configure(Size screen, int imageWidth, int imageHeight, int wallpaperStyle, int[] points)
        {
            _screen = new Rectangle(Point.Empty, screen);
            float scaleX = (float)screen.Width / imageWidth;
            float scaleY = (float)screen.Height / imageHeight;
            switch (wallpaperStyle)
            {
                case 2: // Stretch
                    break;
                case 3: // Fit
                    scaleX = scaleY = Math.Min(scaleX, scaleY);
                    break;
                case 4: // Fill
                case 5: // Span
                    scaleX = scaleY = Math.Max(scaleX, scaleY);
                    break;
                default:
                    scaleX = scaleY = 1f;
                    break;
            }

            float x = (screen.Width - imageWidth * scaleX) / 2f;
            float y = (screen.Height - imageHeight * scaleY) / 2f;
            _scale = Math.Max(0.15f, (scaleX + scaleY) / 2f * imageWidth / 1920f);
            _hasNostrils = points.Length >= 8;
            for (int i = 0; i < 2; i++)
            {
                _eyes[i] = new PointF(x + points[i * 2] * scaleX, y + points[i * 2 + 1] * scaleY);
                if (_hasNostrils)
                    _nostrils[i] = new PointF(x + points[i * 2 + 4] * scaleX, y + points[i * 2 + 5] * scaleY);
            }
            float eyeSpan = _eyes[1].X - _eyes[0].X;
            _ears[0] = new PointF(_eyes[0].X - 0.98f * eyeSpan, _eyes[0].Y + 0.27f * eyeSpan);
            _ears[1] = new PointF(_eyes[1].X + 0.73f * eyeSpan, _eyes[1].Y + 0.33f * eyeSpan);
        }

        internal Rectangle PrepareFrame(long elapsed, bool cycleColors, bool sprayEnabled = true,
            bool simultaneousLasers = false)
        {
            _phase = (int)(elapsed % CycleMilliseconds);
            bool together = _hasNostrils && simultaneousLasers;
            int eyesAge = PairAge(_phase);
            int noseAge = PairAge(_phase + PairMilliseconds);
            _eyeBeam = !_hasNostrils || together ? 1f : PairPower(eyesAge);
            _noseBeam = _hasNostrils ? (together ? 1f : PairPower(noseAge)) : 0f;
            SetSprayFrame(sprayEnabled, together, eyesAge, noseAge);
            _laserColor = cycleColors ? LaserColors[(int)(elapsed / FrameMilliseconds % LaserColors.Length)] : Red;
            Rectangle bounds = Rectangle.Empty;
            for (int i = 0; i < 2; i++)
            {
                Include(ref bounds, _eyes[i], _eyes[i], 70);
                if (_hasNostrils)
                    Include(ref bounds, _nostrils[i], _nostrils[i], 54);

                if (_eyeBeam > 0)
                    PrepareBeam(ref bounds, _eyes[i], i, elapsed,
                        !_hasNostrils || together ? BeamTrailMilliseconds : eyesAge, false);
                if (_noseBeam > 0)
                    PrepareBeam(ref bounds, _nostrils[i], i, elapsed,
                        together ? BeamTrailMilliseconds : noseAge, true);

                if (_earPuffPower > 0)
                    Include(ref bounds, _ears[i], Offset(_ears[i], i, EarJetLength, -115), 205);
                if (_nosePuffPower > 0)
                    Include(ref bounds, _nostrils[i], Offset(_nostrils[i], i, NoseJetLength, 207), 180);
            }
            return Rectangle.Intersect(_screen, bounds);
        }

        private void SetSprayFrame(bool enabled, bool together, int eyesAge, int noseAge)
        {
            _earPuffPower = _nosePuffPower = 0f;
            if (!enabled)
                return;

            if (together)
            {
                int age = eyesAge % PairMilliseconds;
                _earPuff = _nosePuff = age / (float)PairMilliseconds;
                _earPuffPower = _nosePuffPower =
                    Smooth(age / 160f) * Smooth((PairMilliseconds - age) / 320f);
                return;
            }

            float jetDuration = PairMilliseconds + 2 * CrossfadeHalfMilliseconds;
            _earPuff = eyesAge / jetDuration;
            _nosePuff = noseAge / jetDuration;
            _earPuffPower = PuffVisible(_earPuff) ? _eyeBeam : 0f;
            _nosePuffPower = PuffVisible(_nosePuff) ? _noseBeam : 0f;
        }

        internal void Draw(Graphics graphics)
        {
            Color hot = Mix(_laserColor, BeamCore, 0.42f);
            for (int i = 0; i < 2; i++)
            {
                if (_earPuffPower > 0)
                    DrawPuff(graphics, _ears[i], i, _earPuff, _earPuffPower, false);
                if (_nosePuffPower > 0)
                    DrawPuff(graphics, _nostrils[i], i, _nosePuff, _nosePuffPower, true);
            }

            for (int i = 0; i < 2; i++)
            {
                float pulse = 0.87f + 0.13f * (float)Wave(_phase, 33, i * 2);
                if (_eyeBeam > 0)
                    DrawBeam(graphics, _eyes[i], _beamEnds[i], _trailEnds[i], _laserColor, hot, _eyeBeam * pulse, i, false);
                if (_noseBeam > 0)
                    DrawBeam(graphics, _nostrils[i], _beamEnds[i + 2], _trailEnds[i + 2], _laserColor, hot, _noseBeam * pulse, i, true);

                float flicker = 0.85f + 0.15f * (float)Wave(_phase, 22, i);
                DrawEmitter(graphics, _eyes[i], Red, (0.15f + 0.78f * _eyeBeam) * flicker, 1f);
                if (_hasNostrils)
                    DrawEmitter(graphics, _nostrils[i], Red, (0.22f + 0.81f * _noseBeam) * flicker, 0.78f);
            }
        }

        private void DrawBeam(Graphics graphics, PointF start, PointF end, PointF trailEnd,
            Color color, Color hot, float energy, int side, bool nose)
        {
            float width = nose ? 0.82f : 1f;
            DrawLine(graphics, start, trailEnd, color, 29 * width, 20 * energy);
            DrawLine(graphics, start, trailEnd, hot, 7 * width, 41 * energy);
            DrawLine(graphics, start, end, color, 86 * width, 14 * energy);
            DrawLine(graphics, start, end, color, 60 * width, 25 * energy);
            DrawLine(graphics, start, end, color, 38 * width, 46 * energy);
            DrawLine(graphics, start, end, color, 21 * width, 91 * energy);
            DrawLine(graphics, start, end, hot, 10 * width, 234 * energy);
            DrawLine(graphics, start, end, BeamCore, 3.8f * width, 255 * energy);

            for (int i = 0; i < 4; i++)
            {
                float progress = (float)((_phase * (9.0 / CycleMilliseconds) + i * 0.25 + side * 0.17) % 1.0);
                PointF a = Interpolate(start, end, Math.Max(0f, progress - 0.09f));
                PointF b = Interpolate(start, end, progress);
                float pulse = (float)Math.Sin(progress * Math.PI);
                Glow(graphics, b, 26 * width, 0.43f * energy * pulse, color);
                DrawLine(graphics, a, b, BeamCore, 7.2f * width, 230 * energy * pulse);
            }
        }

        private void DrawEmitter(Graphics graphics, PointF point, Color color, float power, float size)
        {
            Glow(graphics, point, 63 * size, power * 0.71f, color);
            Glow(graphics, point, 35 * size, power * 0.84f, color);
            Glow(graphics, point, 16 * size, power * 0.97f, Mix(color, BeamCore, 0.48f));
            float radius = Math.Max(0.8f, 4.7f * size * _scale);
            _core.Color = Color.FromArgb(Alpha(247 * power), color);
            graphics.FillEllipse(_core, point.X - radius, point.Y - radius, radius * 2, radius * 2);
            if (power > 0.46f)
            {
                float flash = 50 * size * power;
                Color rays = Mix(color, BeamCore, 0.63f);
                DrawLine(graphics, Offset(point, 0, flash, 0), Offset(point, 1, flash, 0), rays, 1.6f, 165 * power);
                DrawLine(graphics, Offset(point, 0, 0, -flash * 0.68f), Offset(point, 1, 0, flash * 0.68f),
                    rays, 1.3f, 128 * power);
                Glow(graphics, point, 10 * size, power, BeamCore);
            }
        }

        private void DrawPuff(Graphics graphics, PointF origin, int side, float progress, float power, bool nose)
        {
            // One jet per firing phase. The front rolls outward while new vapor feeds the nozzle.
            float jetLength = nose ? NoseJetLength : EarJetLength;
            float rise = nose ? 207f : -115f;
            for (int i = VaporSpread.Length - 1; i >= 0; i--)
            {
                float age = (progress - i * 0.020f) / 0.66f;
                if (age <= 0 || age >= 1)
                    continue;

                float travel = age * (1.50f - 0.50f * age);
                float spread = VaporSpread[i] * age;
                float curl = (float)Math.Sin(age * 10.5 + i * 0.59 + side * 0.9) * age;
                float x = travel * jetLength + spread * 27 + curl * 31;
                float y = travel * rise + spread * (nose ? 55 : 70) + curl * 33;
                float radius = 8 + age * (nose ? 47 : 58) + (i % 4) * 2;
                float opacity = power * Smooth(age / 0.065f) * (1f - Smooth((age - 0.32f) / 0.68f));
                bool warm = nose && i % 3 == 0;
                Bitmap[] sprites = warm ? _warmVaporSprites : _vaporSprites;
                int level = (int)(opacity * (sprites.Length - 1) + 0.5f);
                if (level == 0)
                    continue;

                PointF point = Offset(origin, side, x, y);
                float extent = radius * 1.32f * _scale;
                graphics.DrawImage(sprites[level], point.X - extent, point.Y - extent, extent * 2, extent * 2);
            }
            Glow(graphics, origin, nose ? 24 : 33, power * 0.81f, Vapor);
        }

        private static float[] BuildVaporSpread()
        {
            var spread = new float[40];
            for (int i = 0; i < spread.Length; i++)
                spread[i] = (float)Math.Sin(i * 2.39996);
            return spread;
        }

        private void DrawLine(Graphics graphics, PointF start, PointF end, Color color, float width, float opacity)
        {
            int alpha = Alpha(opacity);
            if (alpha == 0)
                return;
            _pen.Color = Color.FromArgb(alpha, color);
            _pen.Width = Math.Max(0.5f, width * _scale);
            graphics.DrawLine(_pen, start, end);
        }

        private void Glow(Graphics graphics, PointF point, float radius, float opacity, Color color)
        {
            if (opacity < 0.004f)
                return;
            radius *= _scale;
            _glow.CenterColor = Color.FromArgb(Alpha(255 * opacity), color);
            _glow.ResetTransform();
            _glow.ScaleTransform(radius, radius);
            _glow.TranslateTransform(point.X, point.Y, MatrixOrder.Append);
            graphics.FillEllipse(_glow, point.X - radius, point.Y - radius, radius * 2, radius * 2);
        }

        private void Include(ref Rectangle bounds, PointF start, PointF end, float padding)
        {
            float margin = padding * _scale + 2;
            Rectangle effect = Rectangle.FromLTRB(
                (int)Math.Floor(Math.Min(start.X, end.X) - margin),
                (int)Math.Floor(Math.Min(start.Y, end.Y) - margin),
                (int)Math.Ceiling(Math.Max(start.X, end.X) + margin),
                (int)Math.Ceiling(Math.Max(start.Y, end.Y) + margin));
            bounds = bounds.IsEmpty ? effect : Rectangle.Union(bounds, effect);
        }

        private void PrepareBeam(ref Rectangle bounds, PointF origin, int side, long elapsed, int age, bool nose)
        {
            int index = nose ? side + 2 : side;
            long previous = Math.Max(0, elapsed - Math.Min(BeamTrailMilliseconds, age));
            _beamEnds[index] = RayToEdge(origin, BeamAngle(elapsed, index));
            _trailEnds[index] = RayToEdge(origin, BeamAngle(previous, index));
            Include(ref bounds, origin, _beamEnds[index], 49);
            Include(ref bounds, origin, _trailEnds[index], 19);
        }

        private double BeamAngle(long elapsed, int index)
        {
            long step = elapsed / SweepTargetMilliseconds;
            float blend = Smooth((elapsed % SweepTargetMilliseconds) / (float)SweepTargetMilliseconds);
            const double fullTurn = Math.PI * 2.0;
            double start = SweepTarget(step, index) * fullTurn;
            double change = SweepTarget(step + 1, index) * fullTurn - start;
            if (change > Math.PI)
                change -= fullTurn;
            else if (change < -Math.PI)
                change += fullTurn;

            double angle = start + change * blend;
            return (angle % fullTurn + fullTurn) % fullTurn;
        }

        private double SweepTarget(long step, int index)
        {
            // Hash the timeline and beam independently so skipped frames never change the next angle.
            unchecked
            {
                uint value = _sweepSeed + (uint)step * 0x9E3779B9u + (uint)(index + 1) * 0x85EBCA6Bu;
                value = (value ^ (value >> 16)) * 0x7FEB352Du;
                value = (value ^ (value >> 15)) * 0x846CA68Bu;
                return (value ^ (value >> 16)) / 4294967296.0;
            }
        }

        private static double Wave(int time, int cycles, double phase)
        {
            return Math.Sin(time * (2.0 * Math.PI / CycleMilliseconds) * cycles + phase);
        }

        private static int PairAge(int phase)
        {
            return (phase + CrossfadeHalfMilliseconds) % CycleMilliseconds;
        }

        private static float PairPower(int age)
        {
            const float duration = 2 * CrossfadeHalfMilliseconds;
            return Smooth(age / duration) * Smooth((PairMilliseconds + duration - age) / duration);
        }

        private PointF RayToEdge(PointF origin, double angle)
        {
            double dx = Math.Cos(angle);
            double dy = Math.Sin(angle);
            double xDistance = Math.Abs(dx) < 0.0001 ? double.PositiveInfinity
                : ((dx < 0 ? _screen.Left : _screen.Right) - origin.X) / dx;
            double yDistance = Math.Abs(dy) < 0.0001 ? double.PositiveInfinity
                : ((dy < 0 ? _screen.Top : _screen.Bottom) - origin.Y) / dy;
            double distance = Math.Min(xDistance, yDistance);
            if (distance <= 0)
                distance = Math.Max(_screen.Width, _screen.Height);
            return new PointF((float)(origin.X + dx * distance), (float)(origin.Y + dy * distance));
        }

        private PointF Offset(PointF point, int side, float x, float y)
        {
            return new PointF(point.X + (side == 0 ? -x : x) * _scale, point.Y + y * _scale);
        }

        private static PointF Interpolate(PointF a, PointF b, float amount)
        {
            return new PointF(a.X + (b.X - a.X) * amount, a.Y + (b.Y - a.Y) * amount);
        }

        private static Bitmap[] BuildVaporSprites(Color color)
        {
            const int size = 64;
            var sprites = new Bitmap[20];
            var pixels = new byte[size * size * 4];
            for (int level = 1; level < sprites.Length; level++)
            {
                float opacity = (float)level / (sprites.Length - 1);
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        double dx = (x + 0.5) * 2.0 / size - 1.0;
                        double dy = (y + 0.5) * 2.0 / size - 1.0;
                        double radius = Math.Sqrt(dx * dx + dy * dy);
                        float haze = Math.Max(0f, 1f - (float)radius);
                        float center = Math.Max(0f, 1f - (float)radius * 1.32f);
                        int alpha = Alpha(255 * opacity * (0.17f * haze * haze + 0.60f * center));
                        int offset = (y * size + x) * 4;
                        pixels[offset] = (byte)(color.B * alpha / 255);
                        pixels[offset + 1] = (byte)(color.G * alpha / 255);
                        pixels[offset + 2] = (byte)(color.R * alpha / 255);
                        pixels[offset + 3] = (byte)alpha;
                    }
                }

                Bitmap sprite = new Bitmap(size, size, PixelFormat.Format32bppPArgb);
                var data = sprite.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly,
                    PixelFormat.Format32bppPArgb);
                try { Marshal.Copy(pixels, 0, data.Scan0, pixels.Length); }
                finally { sprite.UnlockBits(data); }
                sprites[level] = sprite;
            }
            return sprites;
        }

        private static Color[] BuildLaserColors()
        {
            var colors = new Color[100];
            double hue, saturation, lightness;
            ImageEffects.RgbToHsl(Red.R, Red.G, Red.B, out hue, out saturation, out lightness);
            for (int i = 0; i < colors.Length; i++)
            {
                int red, green, blue;
                ImageEffects.HslToRgb(hue + i * 360.0 / colors.Length, saturation, lightness, out red, out green, out blue);
                colors[i] = Color.FromArgb(red, green, blue);
            }
            return colors;
        }

        private static Color Mix(Color from, Color to, float amount)
        {
            return Color.FromArgb((int)(from.R + (to.R - from.R) * amount),
                (int)(from.G + (to.G - from.G) * amount), (int)(from.B + (to.B - from.B) * amount));
        }

        private static int Alpha(float value) { return (int)Math.Max(0, Math.Min(255, value)); }
        private static bool PuffVisible(float progress) { return progress > 0 && progress < 1; }

        private static float Smooth(float value)
        {
            value = Math.Max(0f, Math.Min(1f, value));
            return value * value * (3f - 2f * value);
        }

        public void Dispose()
        {
            _pen.Dispose();
            _core.Dispose();
            _glow.Dispose();
            _circle.Dispose();
            foreach (Bitmap sprite in _vaporSprites)
                if (sprite != null) sprite.Dispose();
            foreach (Bitmap sprite in _warmVaporSprites)
                if (sprite != null) sprite.Dispose();
        }
    }

    public sealed class LaserOverlay : IDisposable
    {
        private const int WS_CHILD = 0x40000000;
        private const int WS_EX_NOREDIRECTIONBITMAP = 0x00200000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const uint GW_HWNDPREV = 3;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const int SW_HIDE = 0;
        private const int DesktopRefreshMilliseconds = 1000;
        private static readonly IntPtr HTTRANSPARENT = new IntPtr(-1);
        private static readonly WndProcDelegate StaticWndProc = WindowProc;
        private static readonly string ClassName = "WallpaperRotatorLaserOverlay_" + Guid.NewGuid().ToString("N");
        private const string DesktopIconsClass = "SHELLDLL_DefView";
        private const string WallpaperWorkerClass = "WorkerW";

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public uint cbSize;
            public uint style;
            public WndProcDelegate lpfnWndProc;
            public int cbClsExtra;
            public int cbWndExtra;
            public IntPtr hInstance;
            public IntPtr hIcon;
            public IntPtr hCursor;
            public IntPtr hbrBackground;
            public string lpszMenuName;
            public string lpszClassName;
            public IntPtr hIconSm;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassEx(ref WNDCLASSEX windowClass);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(
            int exStyle,
            string className,
            string windowName,
            int style,
            int x,
            int y,
            int width,
            int height,
            IntPtr parent,
            IntPtr menu,
            IntPtr instance,
            IntPtr param);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int command);

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string windowName);

        [DllImport("user32.dll")]
        private static extern IntPtr GetParent(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr hWnd, ref POINT point);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        [DllImport("oleacc.dll")]
        private static extern int AccessibleObjectFromWindow(
            IntPtr hWnd, uint objectId, ref Guid iid, out IAccessible accessible);

        [DllImport("oleacc.dll")]
        private static extern int AccessibleChildren(
            IAccessible accessible, int start, int count,
            [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] object[] children, out int obtained);

        private readonly Stopwatch _animationClock = new Stopwatch();
        private readonly Rectangle _screen;
        private readonly int _originX;
        private readonly int _originY;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly CompositionBitmap _bitmap;
        private bool _paused;
        private bool _cycleColors;
        private bool _sprayEnabled;
        private bool _simultaneousLasers;
        private readonly Graphics _graphics;
        private readonly LaserScene _scene = new LaserScene();
        private readonly SolidBrush _clear = new SolidBrush(Color.Transparent);
        private IntPtr _hwnd;
        private DesktopCompositionSurface _surface;
        private bool _visible;
        private bool _configured;
        private bool _needsDesktopRefresh = true;
        private int _lastDesktopRefresh;
        private int _iconRevision;
        private Rectangle[] _iconBounds = new Rectangle[0];
        private Rectangle _previousBounds;
        private long _lastFrame = -1;
        private bool _lastCycleColors;
        private bool _lastSprayEnabled;
        private bool _lastSimultaneousLasers;
        private int _lastIconRevision;

        public LaserOverlay()
        {
            WNDCLASSEX windowClass = new WNDCLASSEX();
            windowClass.cbSize = (uint)Marshal.SizeOf(typeof(WNDCLASSEX));
            windowClass.lpfnWndProc = StaticWndProc;
            windowClass.hInstance = GetModuleHandle(null);
            windowClass.lpszClassName = ClassName;
            RegisterClassEx(ref windowClass);

            _originX = GetSystemMetrics(76);
            _originY = GetSystemMetrics(77);
            _screen = new Rectangle(0, 0, Math.Max(1, GetSystemMetrics(78)), Math.Max(1, GetSystemMetrics(79)));
            _bitmap = new CompositionBitmap(_screen.Size);
            try
            {
                _graphics = Graphics.FromImage(_bitmap.Bitmap);
                _graphics.SmoothingMode = SmoothingMode.AntiAlias;
                _timer = new System.Windows.Forms.Timer { Interval = LaserScene.FrameMilliseconds };
                _timer.Tick += OnAnimationTick;
            }
            catch
            {
                if (_graphics != null) _graphics.Dispose();
                _bitmap.Dispose();
                _scene.Dispose();
                _clear.Dispose();
                throw;
            }
        }

        public Exception AnimationError { get; private set; }
        public event EventHandler AnimationFailed;

        public void StartAnimation(bool paused, bool cycleColors, bool sprayEnabled = true,
            bool simultaneousLasers = false)
        {
            _paused = paused;
            _cycleColors = cycleColors;
            _sprayEnabled = sprayEnabled;
            _simultaneousLasers = simultaneousLasers;
            if (paused)
                _animationClock.Stop();
            else if (_configured)
                _animationClock.Start();
            if (_configured && !_timer.Enabled)
                _timer.Start();
        }

        private void OnAnimationTick(object sender, EventArgs args)
        {
            try
            {
                Render(_paused, _cycleColors, _sprayEnabled, _simultaneousLasers);
            }
            catch (Exception ex)
            {
                _timer.Stop();
                AnimationError = ex;
                EventHandler handler = AnimationFailed;
                if (handler != null)
                    handler(this, EventArgs.Empty);
            }
        }

        public void Configure(int imageWidth, int imageHeight, int wallpaperStyle, int[] points)
        {
            _scene.Configure(_screen.Size, imageWidth, imageHeight, wallpaperStyle, points);
            _configured = true;
            _lastFrame = -1;
        }

        private static IntPtr FindDesktopIcons()
        {
            IntPtr shell = GetShellWindow();
            if (shell == IntPtr.Zero)
                return IntPtr.Zero;

            IntPtr icons = FindWindowEx(shell, IntPtr.Zero, DesktopIconsClass, null);
            if (icons != IntPtr.Zero)
                return icons;

            // On the classic desktop, the icon view can live in a top-level WorkerW.
            uint shellProcess;
            GetWindowThreadProcessId(shell, out shellProcess);
            IntPtr worker = IntPtr.Zero;
            while ((worker = FindWindowEx(IntPtr.Zero, worker, WallpaperWorkerClass, null)) != IntPtr.Zero)
            {
                uint workerProcess;
                GetWindowThreadProcessId(worker, out workerProcess);
                if (workerProcess != shellProcess || !IsWindowVisible(worker))
                    continue;

                icons = FindWindowEx(worker, IntPtr.Zero, DesktopIconsClass, null);
                if (icons != IntPtr.Zero)
                    return icons;
            }

            return IntPtr.Zero;
        }

        private bool EnsureDesktopWindow()
        {
            int now = Environment.TickCount;
            if (!_needsDesktopRefresh && unchecked(now - _lastDesktopRefresh) < DesktopRefreshMilliseconds)
                return _visible;
            _lastDesktopRefresh = now;
            _needsDesktopRefresh = false;

            IntPtr icons = FindDesktopIcons();
            IntPtr parent = icons != IntPtr.Zero ? GetParent(icons) : IntPtr.Zero;
            if (parent == IntPtr.Zero)
            {
                DestroyDesktopWindow();
                return false;
            }
            if (_hwnd != IntPtr.Zero && GetParent(_hwnd) != parent)
                DestroyDesktopWindow();

            if (_hwnd == IntPtr.Zero)
            {
                _hwnd = CreateWindowEx(
                    WS_EX_NOREDIRECTIONBITMAP | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE,
                    ClassName, "", WS_CHILD, 0, 0, _screen.Width, _screen.Height,
                    parent, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
                if (_hwnd == IntPtr.Zero)
                    return false;
                _surface = new DesktopCompositionSurface(_hwnd, _screen.Width, _screen.Height);
            }

            // Keep the animation beneath applications and exclude Explorer's icon rectangles.
            if (!UpdateIconBounds(icons))
            {
                HideWindow();
                return false;
            }

            if (!_visible || GetWindow(_hwnd, GW_HWNDPREV) != IntPtr.Zero)
            {
                POINT origin = new POINT { X = _originX, Y = _originY };
                if (!ScreenToClient(parent, ref origin) ||
                    !SetWindowPos(_hwnd, IntPtr.Zero, origin.X, origin.Y, _screen.Width, _screen.Height,
                        SWP_NOACTIVATE | SWP_SHOWWINDOW))
                {
                    DestroyDesktopWindow();
                    return false;
                }
                _visible = true;
                _lastFrame = -1;
            }

            return true;
        }

        private bool UpdateIconBounds(IntPtr icons)
        {
            IntPtr list = FindWindowEx(icons, IntPtr.Zero, "SysListView32", null);
            if (list == IntPtr.Zero || !IsWindowVisible(list))
            {
                if (_iconBounds.Length != 0)
                {
                    _iconBounds = new Rectangle[0];
                    _iconRevision++;
                }
                return true;
            }

            IAccessible accessible = null;
            object[] children = null;
            try
            {
                const uint OBJID_CLIENT = 0xFFFFFFFC;
                Guid iid = typeof(IAccessible).GUID;
                Marshal.ThrowExceptionForHR(AccessibleObjectFromWindow(list, OBJID_CLIENT, ref iid, out accessible));
                if (accessible == null)
                    return false;

                children = new object[accessible.accChildCount];
                var bounds = new System.Collections.Generic.List<Rectangle>(children.Length);
                if (children.Length != 0)
                {
                    int obtained;
                    Marshal.ThrowExceptionForHR(AccessibleChildren(accessible, 0, children.Length, children, out obtained));
                    for (int i = 0; i < obtained; i++)
                    {
                        int x, y, width, height;
                        IAccessible child = children[i] as IAccessible;
                        if (child != null)
                            child.accLocation(out x, out y, out width, out height, 0);
                        else
                            accessible.accLocation(out x, out y, out width, out height, children[i]);

                        if (width > 0 && height > 0)
                            bounds.Add(new Rectangle(x - _originX, y - _originY, width, height));
                    }
                }

                bool changed = _iconBounds.Length != bounds.Count;
                for (int i = 0; !changed && i < bounds.Count; i++)
                    changed = _iconBounds[i] != bounds[i];
                if (changed)
                {
                    _iconBounds = bounds.ToArray();
                    _iconRevision++;
                }
                return true;
            }
            catch (COMException)
            {
                return false;
            }
            finally
            {
                if (children != null)
                {
                    foreach (object child in children)
                    {
                        if (child != null && Marshal.IsComObject(child))
                            Marshal.ReleaseComObject(child);
                    }
                }
                if (accessible != null)
                    Marshal.ReleaseComObject(accessible);
            }
        }

        public void Render(bool paused, bool cycleColors, bool sprayEnabled = true,
            bool simultaneousLasers = false)
        {
            if (!_configured)
                return;
            if (paused)
                _animationClock.Stop();
            else
                _animationClock.Start();

            if (!EnsureDesktopWindow())
                return;

            long frame = _animationClock.ElapsedMilliseconds / LaserScene.FrameMilliseconds;
            if (frame == _lastFrame && cycleColors == _lastCycleColors && sprayEnabled == _lastSprayEnabled
                && simultaneousLasers == _lastSimultaneousLasers && _iconRevision == _lastIconRevision)
                return;

            Rectangle bounds = _scene.PrepareFrame(frame * LaserScene.FrameMilliseconds, cycleColors,
                sprayEnabled, simultaneousLasers);
            Rectangle dirty = _previousBounds.IsEmpty ? bounds : Rectangle.Union(_previousBounds, bounds);
            if (dirty.Width <= 0 || dirty.Height <= 0)
                return;

            _graphics.ResetClip();
            _graphics.SetClip(dirty);
            _graphics.SmoothingMode = SmoothingMode.None;
            _graphics.CompositingMode = CompositingMode.SourceCopy;
            _graphics.FillRectangle(_clear, dirty);
            _graphics.SmoothingMode = SmoothingMode.AntiAlias;
            _graphics.CompositingMode = CompositingMode.SourceOver;
            foreach (Rectangle icon in _iconBounds)
            {
                if (icon.IntersectsWith(bounds))
                    _graphics.ExcludeClip(icon);
            }
            _scene.Draw(_graphics);
            _graphics.Flush(FlushIntention.Sync);
            _previousBounds = bounds;
            try
            {
                _surface.Present(_bitmap, dirty);
            }
            catch (COMException ex)
            {
                const int DeviceRemoved = unchecked((int)0x887A0005);
                const int DeviceReset = unchecked((int)0x887A0007);
                if (GetParent(_hwnd) != IntPtr.Zero && ex.ErrorCode != DeviceRemoved && ex.ErrorCode != DeviceReset)
                    throw;
                DestroyDesktopWindow();
                return;
            }
            _lastFrame = frame;
            _lastCycleColors = cycleColors;
            _lastSprayEnabled = sprayEnabled;
            _lastSimultaneousLasers = simultaneousLasers;
            _lastIconRevision = _iconRevision;
        }

        public void Hide()
        {
            _timer.Stop();
            _configured = false;
            _animationClock.Stop();
            HideWindow();
        }

        private void HideWindow()
        {
            if (_hwnd != IntPtr.Zero && _visible)
            {
                ShowWindow(_hwnd, SW_HIDE);
                _visible = false;
            }
        }

        private static IntPtr WindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == 0x0084) return HTTRANSPARENT;
            if (msg == 0x0014) return new IntPtr(1);
            return DefWindowProc(hWnd, msg, wParam, lParam);
        }

        private void DestroyDesktopWindow()
        {
            if (_surface != null)
            {
                _surface.Dispose();
                _surface = null;
            }
            if (_hwnd != IntPtr.Zero)
            {
                DestroyWindow(_hwnd);
                _hwnd = IntPtr.Zero;
            }
            _visible = false;
        }

        public void Dispose()
        {
            _timer.Dispose();
            DestroyDesktopWindow();
            _graphics.Dispose();
            _bitmap.Dispose();
            _scene.Dispose();
            _clear.Dispose();
        }
    }

    internal sealed class CompositionBitmap : IDisposable
    {
        private GCHandle _storage;
        internal readonly int Stride;
        internal readonly Bitmap Bitmap;
        internal IntPtr Scan0 { get { return _storage.AddrOfPinnedObject(); } }

        internal CompositionBitmap(Size size)
        {
            Stride = checked(size.Width * 4);
            _storage = GCHandle.Alloc(new byte[checked(Stride * size.Height)], GCHandleType.Pinned);
            try
            {
                Bitmap = new Bitmap(size.Width, size.Height, Stride, PixelFormat.Format32bppPArgb, Scan0);
            }
            catch
            {
                _storage.Free();
                throw;
            }
        }

        public void Dispose()
        {
            if (_storage.IsAllocated)
            {
                Bitmap.Dispose();
                _storage.Free();
            }
        }
    }

    internal sealed class DesktopCompositionSurface : IDisposable
    {
        private const uint Bgra8 = 87; // DXGI_FORMAT_B8G8R8A8_UNORM
        private const uint Premultiplied = 1; // DXGI_ALPHA_MODE_PREMULTIPLIED
        private static readonly Guid CompositionDeviceId = new Guid("c37ea93a-e7aa-450d-b16f-9746cb0407f3");
        private static readonly Guid DxgiDeviceId = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        private static readonly Guid TextureId = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

        [StructLayout(LayoutKind.Sequential)]
        private struct Point { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Box
        {
            public int Left, Top, Front, Right, Bottom, Back;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [DllImport("d3d11.dll")]
        private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags,
            IntPtr featureLevels, uint featureLevelCount, uint sdkVersion,
            out IntPtr device, out int featureLevel, out IntPtr context);

        [DllImport("dcomp.dll")]
        private static extern int DCompositionCreateDevice(IntPtr dxgi, ref Guid iid, out IntPtr device);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CommitDelegate(IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateTargetDelegate(IntPtr device, IntPtr window, int topmost, out IntPtr target);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateVisualDelegate(IntPtr device, out IntPtr visual);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int CreateSurfaceDelegate(IntPtr device, int width, int height, uint format, uint alpha, out IntPtr surface);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int SetVisualDelegate(IntPtr instance, IntPtr other);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int BeginDrawDelegate(IntPtr surface, ref Rect rect, ref Guid iid, out IntPtr texture, out Point offset);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int EndDrawDelegate(IntPtr surface);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void UpdateSubresourceDelegate(IntPtr context, IntPtr resource, uint subresource,
            ref Box box, IntPtr source, uint rowPitch, uint depthPitch);

        private IntPtr _context;
        private IntPtr _device;
        private IntPtr _target;
        private IntPtr _visual;
        private IntPtr _surface;
        private bool _initialized;
        private readonly CommitDelegate _commit;
        private readonly BeginDrawDelegate _beginDraw;
        private readonly EndDrawDelegate _endDraw;
        private readonly UpdateSubresourceDelegate _updateSubresource;

        public DesktopCompositionSurface(IntPtr window, int width, int height)
        {
            const int D3DDriverTypeHardware = 1;
            const int D3DDriverTypeWarp = 5;
            const uint D3D11CreateDeviceBgraSupport = 0x20;
            const uint D3D11SdkVersion = 7;
            IntPtr d3d = IntPtr.Zero;
            IntPtr dxgi = IntPtr.Zero;
            try
            {
                int level;
                int result = D3D11CreateDevice(IntPtr.Zero, D3DDriverTypeHardware, IntPtr.Zero, D3D11CreateDeviceBgraSupport,
                    IntPtr.Zero, 0, D3D11SdkVersion, out d3d, out level, out _context);
                if (result < 0)
                    result = D3D11CreateDevice(IntPtr.Zero, D3DDriverTypeWarp, IntPtr.Zero, D3D11CreateDeviceBgraSupport,
                        IntPtr.Zero, 0, D3D11SdkVersion, out d3d, out level, out _context);
                Marshal.ThrowExceptionForHR(result);

                Guid iid = DxgiDeviceId;
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, ref iid, out dxgi));
                iid = CompositionDeviceId;
                Marshal.ThrowExceptionForHR(DCompositionCreateDevice(dxgi, ref iid, out _device));

                // Slots are from IDCompositionDevice, IDCompositionTarget, IDCompositionVisual,
                // IDCompositionSurface and ID3D11DeviceContext in the Windows SDK.
                Marshal.ThrowExceptionForHR(Method<CreateTargetDelegate>(_device, 6)(_device, window, 1, out _target));
                Marshal.ThrowExceptionForHR(Method<CreateVisualDelegate>(_device, 7)(_device, out _visual));
                Marshal.ThrowExceptionForHR(Method<CreateSurfaceDelegate>(_device, 8)(_device, width, height, Bgra8, Premultiplied, out _surface));
                Marshal.ThrowExceptionForHR(Method<SetVisualDelegate>(_visual, 15)(_visual, _surface));
                Marshal.ThrowExceptionForHR(Method<SetVisualDelegate>(_target, 3)(_target, _visual));

                _commit = Method<CommitDelegate>(_device, 3);
                _beginDraw = Method<BeginDrawDelegate>(_surface, 3);
                _endDraw = Method<EndDrawDelegate>(_surface, 4);
                _updateSubresource = Method<UpdateSubresourceDelegate>(_context, 48);
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                Release(ref dxgi);
                Release(ref d3d);
            }
        }

        public void Present(CompositionBitmap bitmap, Rectangle dirty)
        {
            // DirectComposition requires the entire surface to be initialized on its first draw.
            if (!_initialized)
                dirty = new Rectangle(0, 0, bitmap.Bitmap.Width, bitmap.Bitmap.Height);
            Guid iid = TextureId;
            IntPtr texture;
            Point offset;
            var rect = new Rect { Left = dirty.Left, Top = dirty.Top, Right = dirty.Right, Bottom = dirty.Bottom };
            Marshal.ThrowExceptionForHR(_beginDraw(_surface, ref rect, ref iid, out texture, out offset));
            try
            {
                var box = new Box { Left = offset.X, Top = offset.Y, Right = offset.X + dirty.Width,
                    Bottom = offset.Y + dirty.Height, Back = 1 };
                IntPtr start = IntPtr.Add(bitmap.Scan0, dirty.Y * bitmap.Stride + dirty.X * 4);
                _updateSubresource(_context, texture, 0, ref box, start, (uint)bitmap.Stride, 0);
            }
            finally
            {
                Release(ref texture);
                Marshal.ThrowExceptionForHR(_endDraw(_surface));
            }
            Marshal.ThrowExceptionForHR(_commit(_device));
            _initialized = true;
        }

        private static T Method<T>(IntPtr instance, int slot) where T : class
        {
            IntPtr method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(method, typeof(T));
        }

        private static void Release(ref IntPtr instance)
        {
            if (instance != IntPtr.Zero)
            {
                Marshal.Release(instance);
                instance = IntPtr.Zero;
            }
        }

        public void Dispose()
        {
            Release(ref _surface);
            Release(ref _visual);
            Release(ref _target);
            Release(ref _device);
            Release(ref _context);
        }
    }

    public static class DesktopSlideshow
    {
        // The script owns the 10-second cadence and calls Advance() explicitly.
        // This intentionally large native tick prevents Windows from advancing
        // in parallel while still using Explorer's native fade transition.
        private const uint NativeAdvanceDelay = 0x7FFFFFFF;

        public static bool Set(string[] imagePaths)
        {
            if (imagePaths == null || imagePaths.Length == 0)
                return false;

            IDesktopWallpaper wallpaper = CreateWallpaper();
            IShellItemArray items = null;
            try
            {
                items = CreateShellItems(imagePaths);
                ThrowIfFailed(wallpaper.SetWallpaper(null, imagePaths[0]));
                ThrowIfFailed(wallpaper.SetSlideshow(items));
                ThrowIfFailed(wallpaper.SetSlideshowOptions(0, NativeAdvanceDelay));
                ThrowIfFailed(wallpaper.Enable(true));
                return true;
            }
            finally
            {
                if (items != null)
                {
                    try { Marshal.FinalReleaseComObject(items); }
                    catch { }
                }

                try { Marshal.FinalReleaseComObject(wallpaper); }
                catch { }
            }
        }


        public static int GetWallpaperPosition()
        {
            IDesktopWallpaper wallpaper = CreateWallpaper();
            try
            {
                uint position;
                ThrowIfFailed(wallpaper.GetPosition(out position));
                return (int)position;
            }
            finally
            {
                try { Marshal.FinalReleaseComObject(wallpaper); }
                catch { }
            }
        }

        public static bool SetStatic(string wallpaperPath)
        {
            if (String.IsNullOrWhiteSpace(wallpaperPath))
                return false;

            IDesktopWallpaper wallpaper = CreateWallpaper();
            try
            {
                return wallpaper.SetWallpaper(null, wallpaperPath) >= 0;
            }
            finally
            {
                try { Marshal.FinalReleaseComObject(wallpaper); }
                catch { }
            }
        }

        public static bool Advance(bool forward)
        {
            IDesktopWallpaper wallpaper = CreateWallpaper();
            try
            {
                DesktopSlideshowDirection direction = forward
                    ? DesktopSlideshowDirection.Forward
                    : DesktopSlideshowDirection.Backward;
                ThrowIfFailed(wallpaper.AdvanceSlideshow(null, direction));
                return true;
            }
            finally
            {
                try { Marshal.FinalReleaseComObject(wallpaper); }
                catch { }
            }
        }

        public static bool Stop(string currentWallpaperPath)
        {
            bool nativeResult = false;
            IDesktopWallpaper wallpaper = CreateWallpaper();
            try
            {
                try { wallpaper.Enable(false); }
                catch { }
                if (!String.IsNullOrWhiteSpace(currentWallpaperPath))
                    nativeResult = wallpaper.SetWallpaper(null, currentWallpaperPath) >= 0;
            }
            finally
            {
                try { Marshal.FinalReleaseComObject(wallpaper); }
                catch { }
            }

            bool spiResult = WallpaperApi.TrySet(currentWallpaperPath);
            return nativeResult || spiResult;
        }

        public static string[] GetCurrentWallpaperPaths()
        {
            IDesktopWallpaper wallpaper = CreateWallpaper();
            try
            {
                uint count;
                ThrowIfFailed(wallpaper.GetMonitorDevicePathCount(out count));
                var paths = new System.Collections.Generic.List<string>();
                for (uint i = 0; i < count; i++)
                {
                    string monitor;
                    ThrowIfFailed(wallpaper.GetMonitorDevicePathAt(i, out monitor));
                    string path;
                    ThrowIfFailed(wallpaper.GetWallpaper(monitor, out path));
                    if (!String.IsNullOrWhiteSpace(path))
                        paths.Add(path);
                }
                return paths.ToArray();
            }
            finally
            {
                try { Marshal.FinalReleaseComObject(wallpaper); }
                catch { }
            }
        }

        private static IDesktopWallpaper CreateWallpaper()
        {
            Type type = Type.GetTypeFromCLSID(
                new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"),
                true);
            return (IDesktopWallpaper)Activator.CreateInstance(type);
        }

        private static IShellItemArray CreateShellItems(string[] paths)
        {
            IntPtr[] pidls = new IntPtr[paths.Length];
            try
            {
                for (int i = 0; i < paths.Length; i++)
                {
                    IntPtr pidl;
                    uint attributes;
                    ThrowIfFailed(Native.SHParseDisplayName(paths[i], IntPtr.Zero, out pidl, 0, out attributes));
                    pidls[i] = pidl;
                }

                IShellItemArray items;
                ThrowIfFailed(Native.SHCreateShellItemArrayFromIDLists((uint)pidls.Length, pidls, out items));
                return items;
            }
            finally
            {
                foreach (IntPtr pidl in pidls)
                {
                    if (pidl != IntPtr.Zero)
                        Marshal.FreeCoTaskMem(pidl);
                }
            }
        }

        private static void ThrowIfFailed(int hr)
        {
            if (hr < 0)
                Marshal.ThrowExceptionForHR(hr);
        }
    }
}
