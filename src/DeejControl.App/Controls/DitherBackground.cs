using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using SkiaSharp;

namespace DeejControl.Controls;

/// <summary>
/// Animated "3D dithered" background (port of the "Fond 3D tramé" design component): a
/// ray-marched shape that morphs every 8 s between a sound wave, a knob and a mini deej
/// board, lit, then reduced to 1-bit with an 8×8 Bayer matrix and drawn in <see cref="Ink"/>.
/// Rendered at 1/<see cref="PixelSize"/> resolution and upscaled with nearest filtering for
/// the chunky pixel look. Runs as a Skia runtime shader on the GPU; when Skia has no GPU
/// context (software rendering) it draws nothing rather than burn the CPU. The animation
/// only ticks while the window is visible and not minimized.
/// </summary>
public class DitherBackground : Control
{
    public static readonly StyledProperty<Color> InkProperty =
        AvaloniaProperty.Register<DitherBackground, Color>(nameof(Ink), Color.Parse("#A685FF"));

    public static readonly StyledProperty<double> LevelProperty =
        AvaloniaProperty.Register<DitherBackground, double>(nameof(Level), 0.5);

    public static readonly StyledProperty<double> CenterYProperty =
        AvaloniaProperty.Register<DitherBackground, double>(nameof(CenterY), 0.5);

    public static readonly StyledProperty<int> PixelSizeProperty =
        AvaloniaProperty.Register<DitherBackground, int>(nameof(PixelSize), 3);

    public Color Ink { get => GetValue(InkProperty); set => SetValue(InkProperty, value); }
    /// <summary>0..1, amplitude of the wave rings / slider motion.</summary>
    public double Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    /// <summary>Vertical position of the shape's centre, as a fraction of the height from the
    /// top (0.5 = centred). Lets a layout show the shape high in its box.</summary>
    public double CenterY { get => GetValue(CenterYProperty); set => SetValue(CenterYProperty, value); }
    /// <summary>Screen pixels per shader pixel.</summary>
    public int PixelSize { get => GetValue(PixelSizeProperty); set => SetValue(PixelSizeProperty, value); }

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Window? _window;

    // Capped frame rate: the shape moves slowly, and every frame re-composes the whole window.
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(1000.0 / 30) };

    public DitherBackground()
    {
        _timer.Tick += (_, _) =>
        {
            if (!ShouldAnimate) { _timer.Stop(); return; } // resumes via OnWindowPropertyChanged
            if (IsEffectivelyVisible) InvalidateVisual(); // e.g. skip while its tab is hidden
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window != null) _window.PropertyChanged += OnWindowPropertyChanged;
        UpdateTimer();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_window != null) _window.PropertyChanged -= OnWindowPropertyChanged;
        _window = null;
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty)
            UpdateTimer();
    }

    private bool ShouldAnimate =>
        _window is { IsVisible: true } w && w.WindowState != WindowState.Minimized && ShaderSource.Effect != null;

    private void UpdateTimer()
    {
        if (ShouldAnimate) _timer.Start(); else _timer.Stop();
    }

    public override void Render(DrawingContext context)
    {
        if (ShaderSource.Effect == null || Bounds.Width < 1 || Bounds.Height < 1) return;
        var ink = Ink;
        context.Custom(new DrawOp(
            new Rect(Bounds.Size),
            (float)_clock.Elapsed.TotalSeconds,
            (float)Math.Clamp(Level, 0, 1),
            new[] { ink.R / 255f, ink.G / 255f, ink.B / 255f },
            (float)Math.Clamp(CenterY, 0, 1),
            Math.Max(1, PixelSize)));
    }

    private sealed class DrawOp : ICustomDrawOperation
    {
        private readonly float _time, _level, _centerY;
        private readonly float[] _ink;
        private readonly int _px;

        public DrawOp(Rect bounds, float time, float level, float[] ink, float centerY, int px)
        {
            Bounds = bounds; _time = time; _level = level; _ink = ink; _centerY = centerY; _px = px;
        }

        public Rect Bounds { get; }
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature == null) return;
            using var lease = leaseFeature.Lease();
            var gr = lease.GrContext;
            var effect = ShaderSource.Effect;
            if (gr == null || effect == null) return; // no GPU: skip (ray marching on CPU is too slow)

            var w = Math.Max(1, (int)Math.Round(Bounds.Width / _px));
            var h = Math.Max(1, (int)Math.Round(Bounds.Height / _px));
            using var surface = SKSurface.Create(gr, false, new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
            if (surface == null) return;

            var uniforms = new SKRuntimeEffectUniforms(effect)
            {
                ["uRes"] = new[] { (float)w, (float)h },
                ["uTime"] = _time,
                ["uLevel"] = _level,
                ["uInk"] = _ink,
                ["uCenterY"] = _centerY,
            };
            using (var shader = effect.ToShader(false, uniforms))
            using (var paint = new SKPaint { Shader = shader })
            {
                surface.Canvas.Clear(SKColors.Transparent);
                surface.Canvas.DrawRect(0, 0, w, h, paint);
            }

            using var image = surface.Snapshot();
#pragma warning disable CS0618 // FilterQuality.None = nearest-neighbour upscale (pixelated look)
            using var blit = new SKPaint { FilterQuality = SKFilterQuality.None };
#pragma warning restore CS0618
            lease.SkCanvas.DrawImage(image, new SKRect(0, 0, w, h),
                new SKRect(0, 0, (float)Bounds.Width, (float)Bounds.Height), blit);
        }
    }

    /// <summary>The design's GLSL fragment shader, translated to SkSL. Compiled once; null
    /// if compilation fails (the background then simply stays plain).</summary>
    private static class ShaderSource
    {
        public static readonly SKRuntimeEffect? Effect = Compile();

        private static SKRuntimeEffect? Compile()
        {
            try
            {
                var effect = SKRuntimeEffect.Create(Sksl, out var errors);
                if (effect == null) Console.WriteLine($"DitherBackground shader error: {errors}");
                return effect;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DitherBackground shader error: {ex.Message}");
                return null;
            }
        }

        private const string Sksl = """
            uniform float2 uRes;
            uniform float uTime;
            uniform float uLevel;
            uniform float3 uInk;
            uniform float uCenterY; // shape centre, fraction of the height from the top

            float2x2 rot(float a) { float c = cos(a), s = sin(a); return float2x2(c, -s, s, c); }

            // SkSL in Skia m88 (SkiaSharp 2.88) lacks several GLSL built-ins: local versions.
            float sstep(float a, float b, float x) { float k = clamp((x - a) / (b - a), 0.0, 1.0); return k * k * (3.0 - 2.0 * k); }
            float stp(float edge, float x) { return x < edge ? 0.0 : 1.0; }
            float fmod(float x, float y) { return x - y * floor(x / y); }
            float3 refl(float3 i, float3 n) { return i - 2.0 * dot(n, i) * n; }

            // SkSL has no two-argument atan.
            float atan2(float y, float x) {
                if (abs(x) < 1e-6) return y >= 0.0 ? 1.5707963 : -1.5707963;
                float a = atan(y / x);
                if (x < 0.0) a += y >= 0.0 ? 3.14159265 : -3.14159265;
                return a;
            }

            float sdRoundBox(float3 p, float3 b, float r) {
                float3 q = abs(p) - b + r;
                return length(max(q, 0.0)) + min(max(q.x, max(q.y, q.z)), 0.0) - r;
            }
            float sdCyl(float3 p, float r, float h) {
                float2 d = abs(float2(length(p.xz), p.y)) - float2(r, h);
                return min(max(d.x, d.y), 0.0) + length(max(d, 0.0));
            }
            float shapeWave(float3 p) {
                float rings = sin(14.0 * length(p.xz) - uTime * 4.0) * 0.04 * (0.35 + uLevel);
                return (length(p) - 1.05 + rings) * 0.8;
            }
            float shapeKnob(float3 p) {
                float3 q = p; q.y += 0.1;
                float a = atan2(q.z, q.x);
                float ridges = 0.035 * sstep(0.1, 1.0, sin(a * 24.0));
                float body = sdCyl(q, 0.95 - ridges, 0.42) - 0.06;
                float cap = sdCyl(q - float3(0.0, 0.5, 0.0), 0.72, 0.05) - 0.03;
                float mark = length(q - float3(0.0, 0.58, 0.5)) - 0.09;
                return max(min(body, cap), -mark);
            }
            float shapeDeej(float3 p) {
                float d = sdRoundBox(p, float3(1.35, 0.28, 0.85), 0.14);
                for (int i = 0; i < 3; i++) {
                    float fi = float(i);
                    float x = (fi - 1.0) * 0.75;
                    d = max(d, -sdRoundBox(p - float3(x, 0.28, 0.0), float3(0.05, 0.12, 0.64), 0.03));
                    float z = 0.48 * sin(uTime * 0.9 + fi * 2.1) * (0.55 + 0.45 * uLevel);
                    d = min(d, sdRoundBox(p - float3(x, 0.42, z), float3(0.17, 0.1, 0.11), 0.04));
                }
                return d;
            }
            float pick(float i, float a, float b, float c) { return i < 0.5 ? a : (i < 1.5 ? b : c); }
            float map(float3 p) {
                p.yz = rot(0.55) * p.yz;
                p.xz = rot(uTime * 0.28) * p.xz;
                float k = fmod(uTime / 8.0, 3.0);
                float i = floor(k);
                float f = sstep(0.72, 1.0, fract(k));
                float a = shapeWave(p);
                float b = shapeKnob(p);
                float c = shapeDeej(p);
                return mix(pick(i, a, b, c), pick(fmod(i + 1.0, 3.0), a, b, c), f);
            }
            float3 nrm(float3 p) {
                float2 e = float2(0.002, -0.002);
                return normalize(e.xyy * map(p + e.xyy) + e.yyx * map(p + e.yyx) + e.yxy * map(p + e.yxy) + e.xxx * map(p + e.xxx));
            }
            float bayer2(float2 a) { a = floor(a); return fract(dot(a, float2(0.5, a.y * 0.75))); }
            float bayer4(float2 a) { return bayer2(0.5 * a) * 0.25 + bayer2(a); }
            float bayer8(float2 a) { return bayer4(0.5 * a) * 0.25 + bayer2(a); }

            half4 main(float2 fragCoord) {
                // Skia's origin is top-left, GL's bottom-left: flip y to keep the design's orientation.
                float2 fc = float2(fragCoord.x, uRes.y - fragCoord.y);
                float2 uv = (fc - float2(0.5 * uRes.x, (1.0 - uCenterY) * uRes.y)) / min(uRes.x, uRes.y);
                float3 ro = float3(0.0, 0.0, 4.2);
                float3 rd = normalize(float3(uv, -1.6));
                float t = 0.0;
                float hit = 0.0;
                for (int s = 0; s < 80; s++) {
                    float d = map(ro + rd * t);
                    if (d < 0.001) { hit = 1.0; break; }
                    t += d * 0.85;
                    if (t > 9.0) break;
                }
                float L = 0.0;
                if (hit > 0.5) {
                    float3 p = ro + rd * t;
                    float3 n = nrm(p);
                    float3 l = normalize(float3(-0.6, 0.8, 0.6));
                    float dif = max(dot(n, l), 0.0);
                    float rim = pow(1.0 - max(dot(n, -rd), 0.0), 3.0);
                    float spec = pow(max(dot(refl(-l, n), -rd), 0.0), 24.0);
                    L = 0.06 + 0.72 * dif + 0.35 * rim + 0.5 * spec;
                }
                float on = stp(bayer8(fc) + 0.5 / 64.0, L);
                return half4(half3(uInk * on), half(on));
            }
            """;
    }
}
