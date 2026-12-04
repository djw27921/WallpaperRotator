using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WallpaperRotator
{
    public sealed class WallpaperPreview : Form
    {
        public sealed class Frame
        {
            public string Path { get; set; }
            public int SourceIndex { get; set; }
            public int[] Points { get; set; }
        }

        private sealed class PreparedFrame : IDisposable
        {
            internal Bitmap Image;
            internal Bitmap Background;
            internal Color BackColor;

            public void Dispose()
            {
                if (Image != null)
                    Image.Dispose();
                if (Background != null)
                    Background.Dispose();
            }
        }

        private const int FadeMilliseconds = 400;
        private Frame[] _frames;
        private int _frameInterval;
        private bool _dynamicColorEnabled;
        private bool _laserEnabled;
        private bool _cycleColors;
        private bool _spray;
        private bool _simultaneous;
        private readonly ToolStrip _optionsBar = new ToolStrip();
        private readonly LaserScene _scene;
        private readonly System.Windows.Forms.Timer _timer =
            new System.Windows.Forms.Timer { Interval = LaserScene.FrameMilliseconds };
        private readonly Stopwatch _clock = new Stopwatch();
        private readonly CancellationTokenSource _preloadCancellation = new CancellationTokenSource();
        private int _frameIndex;
        private Bitmap _current;
        private Bitmap _outgoing;
        private Bitmap _background;
        private Bitmap _outgoingBackground;
        private Task<PreparedFrame> _preloadedFrame;
        private int _preloadedIndex;
        private long _fadeStart;
        private bool _drawLaser;

        public event EventHandler OptionsChanged;

        public bool DynamicColorEnabled { get { return _dynamicColorEnabled; } }
        public bool LaserEnabled { get { return _laserEnabled; } }
        public bool LaserColorEnabled { get { return _cycleColors; } }
        public bool SprayEnabled { get { return _spray; } }
        public bool SimultaneousLasers { get { return _simultaneous; } }
        public int CurrentSourceIndex { get { return _frames[_frameIndex].SourceIndex; } }

        public WallpaperPreview(Frame[] frames, int frameInterval, bool dynamicColor, bool laser,
            bool cycleColors, bool spray, bool simultaneous)
        {
            _frames = frames;
            _frameInterval = frameInterval;
            _dynamicColorEnabled = dynamicColor;
            _laserEnabled = laser;
            _cycleColors = cycleColors;
            _spray = spray;
            _simultaneous = simultaneous;
            _current = new Bitmap(frames[0].Path);
            _scene = new LaserScene();

            ClientSize = new Size(960, 640);
            MinimumSize = new Size(320, 240);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.Black;
            DoubleBuffered = true;
            ResizeRedraw = true;
            _optionsBar.GripStyle = ToolStripGripStyle.Hidden;
            _optionsBar.Dock = DockStyle.Top;
            AddOption("dynamic", "动态色彩", dynamicColor);
            AddOption("laser", "镭射", laser);
            AddOption("laser-color", "镭射变色", cycleColors);
            AddOption("spray", "喷气", spray);
            AddOption("simultaneous", "眼鼻同时", simultaneous);
            Controls.Add(_optionsBar);
            ConfigureScene();
            _timer.Tick += (sender, args) => Invalidate();
        }

        private void AddOption(string name, string text, bool enabled)
        {
            var button = new ToolStripButton(text)
            {
                CheckOnClick = true,
                Checked = enabled,
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                Tag = name
            };
            button.CheckedChanged += OnOptionChanged;
            _optionsBar.Items.Add(button);
        }

        private void OnOptionChanged(object sender, EventArgs e)
        {
            var button = (ToolStripButton)sender;
            switch ((string)button.Tag)
            {
                case "dynamic": _dynamicColorEnabled = button.Checked; break;
                case "laser": _laserEnabled = button.Checked; break;
                case "laser-color": _cycleColors = button.Checked; break;
                case "spray": _spray = button.Checked; break;
                case "simultaneous": _simultaneous = button.Checked; break;
            }

            ConfigureScene();
            UpdatePlaybackTimer();
            Invalidate();
            EventHandler handler = OptionsChanged;
            if (handler != null)
                handler(this, EventArgs.Empty);
        }

        public void SetFrames(Frame[] frames, int frameInterval, int sourceIndex)
        {
            if (frames == null || frames.Length == 0)
                throw new ArgumentException("预览至少需要一张图片。", "frames");

            int nextIndex = Array.FindIndex(frames, frame => frame.SourceIndex == sourceIndex);
            if (nextIndex < 0)
                nextIndex = 0;
            Bitmap next = new Bitmap(frames[nextIndex].Path);

            if (_preloadedFrame != null)
            {
                ReleasePreloadedFrame(_preloadedFrame);
                _preloadedFrame = null;
            }
            ReleaseBitmap(ref _outgoing);
            ReleaseBitmap(ref _outgoingBackground);
            ReleaseBitmap(ref _background);
            ReleaseBitmap(ref _current);

            _frames = frames;
            _frameInterval = frameInterval;
            _frameIndex = nextIndex;
            _current = next;
            _clock.Restart();
            ConfigureScene();
            UpdatePlaybackTimer();
            PreloadNextFrame();
            Invalidate();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Activate();
            _clock.Start();
            UpdatePlaybackTimer();
            PreloadNextFrame();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!_clock.IsRunning)
                return;

            UpdatePlaybackTimer();
            if (WindowState != FormWindowState.Minimized)
                Invalidate();
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            ReleaseBitmap(ref _background);
            ReleaseBitmap(ref _outgoingBackground);
            if (_current != null)
                ConfigureScene();
        }

        private void UpdatePlaybackTimer()
        {
            _timer.Enabled = WindowState != FormWindowState.Minimized &&
                (_frames.Length > 1 || _drawLaser);
        }

        private void PreloadNextFrame()
        {
            if (_frames.Length < 2 || !_clock.IsRunning || WindowState == FormWindowState.Minimized)
                return;

            int index = (_frameIndex + 1) % _frames.Length;
            if (_preloadedFrame != null)
            {
                if (!_preloadedFrame.IsCompleted || _preloadedIndex == index)
                    return;
                ReleasePreloadedFrame(_preloadedFrame);
            }

            _preloadedIndex = index;
            string path = _frames[index].Path;
            Size size = ClientSize;
            Color backColor = BackColor;
            CancellationToken cancellation = _preloadCancellation.Token;
            _preloadedFrame = Task.Run(() => PrepareFrame(path, size, backColor, cancellation), cancellation);
        }

        private static PreparedFrame PrepareFrame(string path, Size size, Color backColor, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var frame = new PreparedFrame { Image = new Bitmap(path), BackColor = backColor };
            try
            {
                if (size.Width > 0 && size.Height > 0)
                    frame.Background = RenderBackground(frame.Image, size, backColor);
                cancellation.ThrowIfCancellationRequested();
                return frame;
            }
            catch
            {
                frame.Dispose();
                throw;
            }
        }

        private static void ReleasePreloadedFrame(Task<PreparedFrame> frame)
        {
            frame.ContinueWith(completed =>
            {
                if (completed.Status == TaskStatus.RanToCompletion)
                    completed.Result.Dispose();
                else if (completed.IsFaulted)
                    GC.KeepAlive(completed.Exception);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        private void ConfigureScene()
        {
            int[] points = _frames[_frameIndex].Points;
            _drawLaser = _laserEnabled && _scene != null && points != null && points.Length >= 2 &&
                ClientSize.Width > 0 && ClientSize.Height > 0;
            if (_drawLaser)
                _scene.Configure(ClientSize, _current.Width, _current.Height, 3, points);
        }

        private void AdvanceFrame(long elapsed)
        {
            int index = (int)(elapsed / _frameInterval % _frames.Length);
            if (index == _frameIndex)
                return;

            Bitmap next;
            Bitmap nextBackground = null;
            if (_preloadedFrame != null && _preloadedIndex == index &&
                _preloadedFrame.Status == TaskStatus.RanToCompletion)
            {
                using (PreparedFrame prepared = _preloadedFrame.Result)
                {
                    next = prepared.Image;
                    prepared.Image = null;
                    if (prepared.Background != null && prepared.Background.Size == ClientSize &&
                        prepared.BackColor == BackColor)
                    {
                        nextBackground = prepared.Background;
                        prepared.Background = null;
                    }
                }
                _preloadedFrame = null;
            }
            else
                next = new Bitmap(_frames[index].Path);

            ReleaseBitmap(ref _outgoing);
            ReleaseBitmap(ref _outgoingBackground);
            if (_frames[index].SourceIndex != _frames[_frameIndex].SourceIndex)
            {
                _outgoing = _current;
                _outgoingBackground = _background;
                _fadeStart = elapsed;
            }
            else
            {
                _current.Dispose();
                ReleaseBitmap(ref _background);
            }

            _current = next;
            _background = nextBackground;
            _frameIndex = index;
            ConfigureScene();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (WindowState == FormWindowState.Minimized || ClientSize.Width <= 0 || ClientSize.Height <= 0)
                return;

            long elapsed = _clock.ElapsedMilliseconds;
            AdvanceFrame(elapsed);
            PreloadNextFrame();
            if (_outgoing != null && elapsed - _fadeStart >= FadeMilliseconds)
            {
                ReleaseBitmap(ref _outgoing);
                ReleaseBitmap(ref _outgoingBackground);
            }

            Graphics graphics = e.Graphics;
            graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
            if (_outgoing == null)
            {
                if (_background == null)
                    _background = RenderBackground(_current, ClientSize, BackColor);
                graphics.DrawImageUnscaled(_background, Point.Empty);
            }
            else
            {
                if (_outgoingBackground == null)
                    _outgoingBackground = RenderBackground(_outgoing, ClientSize, BackColor);
                graphics.DrawImageUnscaled(_outgoingBackground, Point.Empty);
                using (var attributes = new ImageAttributes())
                {
                    attributes.SetColorMatrix(new ColorMatrix
                    {
                        Matrix33 = (float)(elapsed - _fadeStart) / FadeMilliseconds
                    });
                    graphics.DrawImage(_current, GetImageBounds(_current, ClientSize), 0, 0, _current.Width, _current.Height,
                        GraphicsUnit.Pixel, attributes);
                }
            }

            if (_drawLaser)
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                _scene.PrepareFrame(elapsed, _cycleColors, _spray, _simultaneous);
                _scene.Draw(graphics);
            }
            base.OnPaint(e);
        }

        private static Bitmap RenderBackground(Bitmap image, Size clientSize, Color backColor)
        {
            var background = new Bitmap(clientSize.Width, clientSize.Height, PixelFormat.Format32bppPArgb);
            try
            {
                using (Graphics graphics = Graphics.FromImage(background))
                {
                    graphics.Clear(backColor);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    graphics.DrawImage(image, GetImageBounds(image, clientSize));
                }
                return background;
            }
            catch
            {
                background.Dispose();
                throw;
            }
        }

        private static void ReleaseBitmap(ref Bitmap bitmap)
        {
            if (bitmap != null)
            {
                bitmap.Dispose();
                bitmap = null;
            }
        }

        private static Rectangle GetImageBounds(Bitmap image, Size clientSize)
        {
            float scale = Math.Min((float)clientSize.Width / image.Width, (float)clientSize.Height / image.Height);
            int width = (int)Math.Round(image.Width * scale);
            int height = (int)Math.Round(image.Height * scale);
            return new Rectangle((clientSize.Width - width) / 2, (clientSize.Height - height) / 2, width, height);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _current != null)
            {
                _timer.Dispose();
                _clock.Stop();
                _preloadCancellation.Cancel();
                _preloadCancellation.Dispose();
                if (_preloadedFrame != null)
                {
                    ReleasePreloadedFrame(_preloadedFrame);
                    _preloadedFrame = null;
                }
                ReleaseBitmap(ref _background);
                ReleaseBitmap(ref _outgoingBackground);
                ReleaseBitmap(ref _outgoing);
                ReleaseBitmap(ref _current);
                if (_scene != null)
                    _scene.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
