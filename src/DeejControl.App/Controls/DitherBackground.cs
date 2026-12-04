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
/// Animated "3D dithered" illustration: a ray-marched shape that morphs every 8 s between a
/// pulsing speaker, a rotary encoder turning in detents inside its LED ring, and a mini deej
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
    /// <summary>0..1, strength of the motion (speaker kick, knob travel, fader swing).</summary>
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

    /// <summary>The fragment shader, in SkSL. Compiled once; null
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
            float sdTorus(float3 p, float R, float r) {
                return length(float2(length(p.xz) - R, p.y)) - r;
            }

            // Each shape returns x = distance, y = material (1 plain, 2 LED off, 3 LED on).

            // Speaker seen 3/4 front: frame, rubber surround, cone and dust cap pushed out on
            // every beat, ripples running across the cone.
            float2 shapeSpeaker(float3 p) {
                p *= 1.15; // a bit smaller than the other shapes (distance rescaled on return)
                p.yz = rot(1.15) * p.yz;
                p.xz = rot(0.25 * sin(uTime * 0.3)) * p.xz;
                p.xy = rot(0.3 * sin(uTime * 0.21)) * p.xy;
                float k = exp(-fract(uTime * 1.8) * 7.0) * (0.6 + 0.4 * uLevel);
                float r = length(p.xz);
                float frame = sdTorus(p, 1.28, 0.08);
                float back = max(sdCyl(p - float3(0.0, -0.25, 0.0), 1.3, 0.18) - 0.03, 1.18 - r);
                float sur = sdTorus(p - float3(0.0, 0.02 + 0.06 * k, 0.0), 1.06, 0.12);
                float coneY = -0.42 * (1.0 - r / 0.98) + 0.14 * k * (1.0 - r) + 0.02 * sin(r * 28.0 - uTime * 10.0) * k;
                float cone = max(abs(p.y - coneY) - 0.025, r - 1.0);
                float capY = -0.3 + 0.14 * k;
                float cap = max(length(p - float3(0.0, capY + 0.02, 0.0)) - 0.33, capY - p.y);
                return float2(min(min(min(frame, sur), min(cone, cap)), back) * 0.8 / 1.15, 1.0);
            }

            // Simulated volume, 0..1: someone turning the encoder back and forth.
            float vol() {
                return clamp(0.52 + (0.16 + 0.32 * uLevel) * sin(uTime * 0.55) + 0.12 * sin(uTime * 1.37 + 1.0), 0.0, 1.0);
            }

            // Rotary encoder turning in detents, ringed by LEDs lit from a fixed start up to
            // the knob's marker, in the direction the knob turns.
            float2 shapeEncoder(float3 p) {
                p.yz = rot(0.62) * p.yz;
                p.xz = rot(0.35 * sin(uTime * 0.23)) * p.xz;
                float x = vol() * 20.0;
                // travel: angle turned from zero volume (a full turn at 100 %); snaps at the end of each detent
                float travel = (floor(x) + sstep(0.75, 1.0, fract(x))) / 20.0 * 6.2831853;
                float start = 3.7;            // angle of the marker (and first LED) at zero volume
                float markA = start - travel; // rot(a) turns coordinates by -a: the knob turns by -ang
                float3 q = p; q.y += 0.05; q.xz = rot(markA - 1.5707963) * q.xz;
                float a = atan2(q.z, q.x);
                float ridges = 0.025 * sstep(0.2, 1.0, sin(a * 40.0));
                float body = sdCyl(q, 0.78 - ridges, 0.40) - 0.05;
                float cap = sdCyl(q - float3(0.0, 0.43, 0.0), 0.62, 0.04) - 0.03;
                float mark = sdRoundBox(q - float3(0.0, 0.5, 0.42), float3(0.05, 0.08, 0.2), 0.03);
                float2 res = float2(max(min(body, cap), -mark), 1.0);

                float N = 20.0;
                float sec = 6.2831853 / N;
                float id = floor((atan2(p.z, p.x) - start) / sec + 0.5);
                float la = start + id * sec;
                float led = sdRoundBox(p - float3(cos(la) * 1.2, -0.35, sin(la) * 1.2), float3(0.07, 0.04, 0.07), 0.035);
                // LED i (counted from the start, in the knob's direction) is lit once the marker passed it
                float steps = fmod(-id, N);
                float lit = stp(steps * sec + 0.5 * sec, travel);
                if (led < res.x) res = float2(led, 2.0 + lit);
                return res;
            }

            // Mini deej board: three faders sliding in their slots.
            float2 shapeDeej(float3 p) {
                p.yz = rot(0.55) * p.yz;
                p.xz = rot(uTime * 0.28) * p.xz;
                float d = sdRoundBox(p, float3(1.35, 0.28, 0.85), 0.14);
                for (int i = 0; i < 3; i++) {
                    float fi = float(i);
                    float x = (fi - 1.0) * 0.75;
                    d = max(d, -sdRoundBox(p - float3(x, 0.28, 0.0), float3(0.05, 0.12, 0.64), 0.03));
                    float z = 0.48 * sin(uTime * 0.9 + fi * 2.1) * (0.55 + 0.45 * uLevel);
                    d = min(d, sdRoundBox(p - float3(x, 0.42, z), float3(0.17, 0.1, 0.11), 0.04));
                }
                return float2(d, 1.0);
            }

            float2 pick(float i, float2 a, float2 b, float2 c) { return i < 0.5 ? a : (i < 1.5 ? b : c); }

            // Speaker -> encoder -> deej, 8 s each, morphing over the last ~2 s.
            float2 map(float3 p) {
                float k = fmod(uTime / 8.0, 3.0);
                float i = floor(k);
                float f = sstep(0.72, 1.0, fract(k));
                float2 a = shapeSpeaker(p);
                float2 b = shapeEncoder(p);
                float2 c = shapeDeej(p);
                float2 cur = pick(i, a, b, c);
                float2 nxt = pick(fmod(i + 1.0, 3.0), a, b, c);
                return float2(mix(cur.x, nxt.x, f), f < 0.5 ? cur.y : nxt.y);
            }
            float3 nrm(float3 p) {
                float2 e = float2(0.002, -0.002);
                return normalize(e.xyy * map(p + e.xyy).x + e.yyx * map(p + e.yyx).x + e.yxy * map(p + e.yxy).x + e.xxx * map(p + e.xxx).x);
            }
            float bayer2(float2 a) { a = floor(a); return fract(dot(a, float2(0.5, a.y * 0.75))); }
            float bayer4(float2 a) { return bayer2(0.5 * a) * 0.25 + bayer2(a); }
            float bayer8(float2 a) { return bayer4(0.5 * a) * 0.25 + bayer2(a); }

            half4 main(float2 fragCoord) {
                // Skia's origin is top-left, GL's bottom-left: flip y to keep the design's orientation.
                float2 fc = float2(fragCoord.x, uRes.y - fragCoord.y);
                float2 uv = (fc - float2(0.5 * uRes.x, (1.0 - uCenterY) * uRes.y)) / min(uRes.x, uRes.y);
                float3 ro = float3(0.0, 0.0, 5.6);
                float3 rd = normalize(float3(uv, -1.6));
                float t = 0.0;
                float hit = 0.0;
                float mat = 0.0;
                for (int s = 0; s < 90; s++) {
                    float2 h = map(ro + rd * t);
                    if (h.x < 0.001) { hit = 1.0; mat = h.y; break; }
                    t += h.x * 0.85;
                    if (t > 10.0) break;
                }
                float L = 0.0;
                if (hit > 0.5) {
                    float3 p = ro + rd * t;
                    float3 n = nrm(p);
                    float3 l = normalize(float3(-0.6, 0.8, 0.6));
                    float dif = max(dot(n, l), 0.0);
                    float rim = pow(1.0 - max(dot(n, -rd), 0.0), 3.0);
                    float spec = pow(max(dot(refl(-l, n), -rd), 0.0), 24.0);
                    L = 0.05 + 0.7 * dif + 0.3 * rim + 0.5 * spec;
                    if (mat > 2.5) L = 1.2;                    // lit LED: solid
                    else if (mat > 1.5) L = 0.1 + 0.18 * dif;  // unlit LED: faint
                }
                float on = stp(bayer8(fc) + 0.5 / 64.0, L);
                return half4(half3(uInk * on), half(on));
            }
            """;
    }
}
