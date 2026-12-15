using System.Windows;
using System.Windows.Media;

namespace RoboGUI.App.Controls;

/// <summary>
/// 拷贝过程中的"沙粒流"动画：细小沙粒从源端缓慢漂向目的端（带浮沉与摇摆，像在水中悬浮），
/// 流速与当前拷贝速度正相关，沙粒漂到右端后由右向左横向逐渐累积。
/// 全部在 OnRender 里自绘（无布局开销、无子元素），只依赖三个只读属性。
/// </summary>
public sealed class DigitStreamControl : FrameworkElement
{
    private static readonly Color[] Palette =
    [
        Color.FromRgb(0xFF, 0xD0, 0x8A), // 沙金
        Color.FromRgb(0xFF, 0xA9, 0x5E), // 琥珀
        Color.FromRgb(0xFF, 0x7E, 0x9E), // 玫粉
        Color.FromRgb(0xF2, 0x5E, 0x7A), // 珊瑚
        Color.FromRgb(0xC7, 0x9B, 0xFF), // 淡紫
        Color.FromRgb(0x7B, 0xE3, 0xFF), // 水蓝
    ];

    private const int ParticleCount = 72;
    private const int Lanes = 4;
    private const int PileColumns = 52;
    private const int PileRows = 11;

    private static readonly Brush BackplateBrush = CreateBackplate();
    private static readonly Brush NodeBrush = CreateSolid(Color.FromRgb(0xFF, 0x7A, 0xB8));
    private static readonly Brush NodeGlowBrush = CreateSolid(Color.FromArgb(0x48, 0xFF, 0x7A, 0xB8));
    private static readonly Pen WirePen = CreateWirePen();
    private static readonly Brush[] GrainBrushes = CreateGrainBrushes();
    private static readonly Brush[] GlowBrushes = CreateGlowBrushes();

    private readonly Particle[] _particles = new Particle[ParticleCount];
    private readonly Random _random = new();

    private double _clock;
    private TimeSpan _lastFrame;
    private bool _running;

    public DigitStreamControl()
    {
        for (var i = 0; i < _particles.Length; i++)
        {
            _particles[i] = new Particle();
            Respawn(_particles[i], _random.NextDouble());
        }

        IsVisibleChanged += (_, _) => UpdateLoop();
        Loaded += (_, _) => UpdateLoop();
        Unloaded += (_, _) => UpdateLoop();
    }

    /// <summary>当前拷贝速度（字节/秒）。沙粒漂移速度与它正相关；为 0 时颗粒静止。</summary>
    public static readonly DependencyProperty SpeedProperty = DependencyProperty.Register(
        nameof(Speed),
        typeof(double),
        typeof(DigitStreamControl),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Speed
    {
        get => (double)GetValue(SpeedProperty);
        set => SetValue(SpeedProperty, value);
    }

    /// <summary>已完成百分比（0-100），决定目的端累积的沙粒数量。</summary>
    public static readonly DependencyProperty PercentProperty = DependencyProperty.Register(
        nameof(Percent),
        typeof(double),
        typeof(DigitStreamControl),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Percent
    {
        get => (double)GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    /// <summary>是否正在拷贝。为 false 时停止动画循环，只保留静态画面。</summary>
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive),
        typeof(bool),
        typeof(DigitStreamControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, OnIsActiveChanged));

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    private static void OnIsActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((DigitStreamControl)d).UpdateLoop();

    private void UpdateLoop()
    {
        var shouldRun = IsActive && IsVisible && IsLoaded;
        if (shouldRun && !_running)
        {
            _running = true;
            _lastFrame = TimeSpan.Zero;
            CompositionTarget.Rendering += OnRendering;
        }
        else if (!shouldRun && _running)
        {
            _running = false;
            CompositionTarget.Rendering -= OnRendering;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs args)
        {
            return;
        }

        var dt = _lastFrame == TimeSpan.Zero ? 0 : (args.RenderingTime - _lastFrame).TotalSeconds;
        _lastFrame = args.RenderingTime;
        Advance(Math.Clamp(dt, 0, 0.1));
        InvalidateVisual();
    }

    private void Advance(double dt)
    {
        _clock += dt;

        var flow = FlowSpeed(Speed);
        if (flow <= 0)
        {
            return; // 拷贝停顿：颗粒原地静止
        }

        foreach (var particle in _particles)
        {
            // 水中悬浮的缓急起伏：同一颗沙粒也会忽快忽慢地漂
            var drift = 0.82 + (0.18 * Math.Sin((_clock * 0.7) + particle.Phase));
            particle.X += flow * particle.Speed * drift * dt;
            if (particle.X >= 1.0)
            {
                Respawn(particle, 0);
            }
        }
    }

    /// <summary>字节/秒 → 每秒走完的流宽比例（对数映射，整体偏慢，呈水中漂移的节奏）。</summary>
    private static double FlowSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 1)
        {
            return 0;
        }

        var megabytes = bytesPerSecond / (1024.0 * 1024.0);
        return Math.Clamp(0.025 + (Math.Log10(1 + megabytes) * 0.085), 0.02, 0.5);
    }

    private void Respawn(Particle particle, double x)
    {
        particle.X = x;
        particle.Lane = (_random.Next(Lanes) + _random.NextDouble()) / Lanes;
        particle.Speed = 0.7 + (_random.NextDouble() * 0.6);
        particle.Phase = _random.NextDouble() * Math.PI * 2;
        particle.Sway = 0.004 + (_random.NextDouble() * 0.012);
        particle.Bob = 2.0 + (_random.NextDouble() * 4.0);
        particle.BobSpeed = 0.6 + (_random.NextDouble() * 0.9);
        particle.Radius = 1.1 + (_random.NextDouble() * 1.4);
        particle.Color = _random.Next(Palette.Length);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // 底板：紫红 → 深紫
        dc.DrawRoundedRectangle(BackplateBrush, null, new Rect(0, 0, width, height), 8, 8);

        var streamLeft = 30.0;
        var streamRight = width - 12;
        var span = Math.Max(1.0, streamRight - streamLeft);
        var laneTop = 12.0;
        var laneSpan = Math.Max(1.0, height - 24.0);

        // 源端节点（带呼吸光环）
        var node = new Point(16, height / 2);
        var pulse = 1 + (0.18 * Math.Sin(_clock * 3.2));
        dc.DrawEllipse(NodeGlowBrush, null, node, 11 * pulse, 11 * pulse);
        dc.DrawEllipse(NodeBrush, null, node, 5.0, 5.0);
        dc.DrawLine(WirePen, new Point(node.X + 10, height / 2), new Point(streamRight, height / 2));

        // 漂移中的沙粒
        if (IsActive)
        {
            foreach (var particle in _particles)
            {
                var edge = Math.Min(1, particle.X / 0.06) * Math.Min(1, (1 - particle.X) / 0.08);
                var shimmer = 0.72 + (0.28 * Math.Sin((particle.Phase * 2.3) + (_clock * 2.2)));
                var alpha = edge * shimmer;
                if (alpha <= 0.03)
                {
                    continue;
                }

                var x = streamLeft + ((particle.X + (Math.Sin((_clock * 0.8 * particle.BobSpeed) + particle.Phase) * particle.Sway)) * span);
                var y = laneTop + (particle.Lane * laneSpan) + (Math.Sin((_clock * particle.BobSpeed) + (particle.Phase * 1.7)) * particle.Bob);

                dc.PushOpacity(alpha * 0.55);
                var glow = particle.Radius * 3.2;
                dc.DrawEllipse(GlowBrushes[particle.Color], null, new Point(x, y), glow, glow);
                dc.Pop();

                dc.PushOpacity(alpha);
                dc.DrawEllipse(GrainBrushes[particle.Color], null, new Point(x, y), particle.Radius, particle.Radius);
                dc.Pop();
            }
        }

        // 右端沙堆：不设容器框，沙粒由右向左横向堆积（密排，像横放的沙漏）
        var pileWidth = Math.Clamp(width * 0.26, 160, 300);
        var pileTop = 8.0;
        var pileBottom = height - 8;
        var cellWidth = pileWidth / PileColumns;
        var cellHeight = Math.Max(1.0, (pileBottom - pileTop) / PileRows);

        var capacity = PileColumns * PileRows;
        var filled = (int)Math.Round(Math.Clamp(Percent / 100.0, 0, 1) * capacity);
        var newest = Math.Max(0, filled - PileRows * 2);

        for (var i = 0; i < filled; i++)
        {
            var columnFromRight = i / PileRows;
            var row = i % PileRows;
            var jitterX = (Hash(i) - 0.5) * 0.55;
            var jitterY = (Hash(i + 977) - 0.5) * 0.55;
            var cx = width - 10 - ((columnFromRight + 0.5 + jitterX) * cellWidth);
            var cy = pileBottom - ((row + 0.5 + jitterY) * cellHeight);
            var radius = 1.6 + (Hash(i + 31) * 1.0);
            var color = (int)(Hash(i + 7) * Palette.Length) % Palette.Length;
            var isNewest = i >= newest;
            var twinkle = 0.62 + (0.38 * Math.Sin((_clock * 1.8) + (i * 0.7)));
            var alpha = isNewest ? Math.Min(1.0, 0.62 + twinkle) : 0.5 + (0.38 * twinkle);

            if (isNewest)
            {
                var glow = radius * 3.4;
                dc.PushOpacity(alpha * 0.5);
                dc.DrawEllipse(GlowBrushes[color], null, new Point(cx, cy), glow, glow);
                dc.Pop();
            }

            dc.PushOpacity(alpha);
            dc.DrawEllipse(GrainBrushes[color], null, new Point(cx, cy), radius, radius);
            dc.Pop();
        }
    }

    /// <summary>按索引生成稳定的 0-1 伪随机数，保证沙粒位置不随帧抖动。</summary>
    private static double Hash(int i)
    {
        unchecked
        {
            var x = (uint)(i + 1) * 2654435761u;
            x ^= x >> 15;
            x *= 2246822519u;
            x ^= x >> 13;
            return (x & 0xFFFFFF) / (double)0x1000000;
        }
    }

    private static Brush CreateBackplate()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            [
                new GradientStop(Color.FromRgb(0xA2, 0x15, 0x6A), 0),
                new GradientStop(Color.FromRgb(0x4A, 0x10, 0x50), 0.55),
                new GradientStop(Color.FromRgb(0x17, 0x07, 0x2B), 1),
            ],
        };
        brush.Freeze();
        return brush;
    }

    private static Brush CreateSolid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen CreateWirePen()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 0),
            GradientStops =
            [
                new GradientStop(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF), 0),
                new GradientStop(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF), 0.6),
                new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1),
            ],
        };
        brush.Freeze();
        var pen = new Pen(brush, 1);
        pen.Freeze();
        return pen;
    }

    private static Brush[] CreateGrainBrushes()
    {
        var brushes = new Brush[Palette.Length];
        for (var i = 0; i < Palette.Length; i++)
        {
            brushes[i] = CreateSolid(Palette[i]);
        }

        return brushes;
    }

    private static Brush[] CreateGlowBrushes()
    {
        var brushes = new Brush[Palette.Length];
        for (var i = 0; i < Palette.Length; i++)
        {
            var c = Palette[i];
            var brush = new RadialGradientBrush
            {
                GradientStops =
                [
                    new GradientStop(Color.FromArgb(0x99, c.R, c.G, c.B), 0.0),
                    new GradientStop(Color.FromArgb(0x33, c.R, c.G, c.B), 0.45),
                    new GradientStop(Color.FromArgb(0x00, c.R, c.G, c.B), 1.0),
                ],
            };
            brush.Freeze();
            brushes[i] = brush;
        }

        return brushes;
    }

    private sealed class Particle
    {
        public double X;
        public double Lane;
        public double Speed;
        public double Phase;
        public double Sway;
        public double Bob;
        public double BobSpeed;
        public double Radius;
        public int Color;
    }
}
