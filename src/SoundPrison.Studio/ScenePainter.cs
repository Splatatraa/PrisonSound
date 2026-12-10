using Godot;
using SoundPrison.Core;
using SoundPrison.Pipeline;
using Variant = SoundPrison.Core.Variant;

namespace SoundPrison.Studio;

public partial class ScenePainter : Node2D
{
    private readonly Dictionary<int, SimulationEvent> retired = [];
    private readonly List<SimulationEvent> effects = [];
    private readonly List<(double Time, int Count)> counters = [];
    private Replay? replay;
    private ShaderMaterial? background;
    private ShaderMaterial? bandMaterial;
    private ColorRect? bandPlane;
    private readonly Vector4[] bandShapes = new Vector4[8];
    private readonly Vector4[] bandColors = new Vector4[8];
    private readonly List<SimulationEvent> releases = [];
    private SimulationEvent? finale;
    private VisualSettings visual = new();
    private Vector2 bounds = new(1080, 1920);
    private double time;
    private float scale, unit;
    private Vec camera;
    private Vector2 center;
    private double lastRemoval = -10;
    private Color[] palette = [new("#ac75ff"), new("#ec75d2"), new("#79a8ff")];
    private Color glow = new("#9162fb");
    private bool diagnostics;
    private float[]? bassEnvelope;
    private double[] solView = [];
    private readonly SystemFont font = new()
    {
        FontNames = ["Bahnschrift", "Segoe UI", "Arial"], FontWeight = 400
    };

    public override void _Ready()
    {
        var plane = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Size = bounds };
        background = new ShaderMaterial { Shader = GD.Load<Shader>("res://Backdrop.gdshader") };
        plane.Material = background;
        AddChild(plane);
        plane.ShowBehindParent = true;
        bandMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://Bands.gdshader") };
        bandPlane = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, Size = bounds,
            Material = bandMaterial, ShowBehindParent = true, Visible = false };
        AddChild(bandPlane);
        Tint();
    }

    public void Configure(Replay? value, Vector2 size, VisualSettings settings, bool debugging = false, float[]? bass = null)
    {
        bounds = size;
        unit = size.X / 1080;
        visual = settings;
        diagnostics = debugging;
        bassEnvelope = bass;
        if (font.FontNames[0] != visual.Typeface)
            font.FontNames = [visual.Typeface, "Segoe UI", "Arial"];
        if (GetChildCount() > 0 && GetChild(0) is ColorRect plane)
            plane.Size = size;
        if (bandPlane is not null)
        {
            bandPlane.Size = size;
            bandPlane.Visible = value?.Spec.DisplayLayers is not null;
        }
        if (!ReferenceEquals(replay, value))
        {
            replay = value;
            solView = value?.Spec.Variant == Variant.Sol && value.Spec.SolEnvelopeRadius is null ? SolView(value) : [];
            effects.Clear();
            retired.Clear();
            counters.Clear();
            releases.Clear();
            finale = null;
            if (value is not null)
                foreach (var item in value.Events)
                {
                    if (item.Kind is EventKind.Crossing or EventKind.Chain)
                    {
                        retired.Add(item.RingId, item);
                        counters.Add((item.Time, item.Remaining));
                    }
                    if (item.Kind == EventKind.FinalEscape)
                        finale = item;
                    if (value.Spec.Bands is not null && item.Kind is EventKind.BandCleared or EventKind.FinalEscape)
                        counters.Add((item.Time, item.Remaining));
                    if (value.Spec.Variant is (Variant.Cavern or Variant.Sol) && item.Kind is
                        EventKind.CavernPass or EventKind.CavernReturn or EventKind.FinalEscape)
                        counters.Add((item.Time, item.Remaining));
                    if (item.Kind is EventKind.BandExit or EventKind.CavernPass or EventKind.FinalEscape)
                        releases.Add(item);
                    if (item.Kind is EventKind.Crossing or EventKind.Chain or EventKind.BandExit or EventKind.CavernPass or EventKind.FinalEscape ||
                        item.Kind == EventKind.Impact && item.Intensity > 0.09)
                        effects.Add(item);
                }
        }
        Tint();
        At(time);
    }

    public void At(double value)
    {
        time = replay is null ? 0 : Math.Clamp(value, 0, replay.Spec.Duration);
        if (replay is { } source)
        {
            double beat = source.Spec.Music.Length == 0 ? 0.32 : Pulse(source.Spec.Music, time);
            background?.SetShaderParameter("energy", (float)(beat * Math.Clamp(visual.MusicMotion, 0, 1.5)));
            background?.SetShaderParameter("freedom", (float)Freedom());
            background?.SetShaderParameter("clock", (float)time);
            if (source.Spec.DisplayLayers is not null)
            {
                Camera(source, source.At(time));
                double energy = beat;
                if (bassEnvelope is { Length: > 0 } bass)
                {
                    double frame = Math.Clamp(time * 100, 0, bass.Length - 1);
                    int first = (int)frame, next = Math.Min(first + 1, bass.Length - 1);
                    double fraction = frame - first;
                    energy = 0.24 * beat + 0.76 * (bass[first] + (bass[next] - bass[first]) * fraction);
                }
                UpdateBands(source, energy);
            }
            if (finale is { } && time >= finale.Time)
            {
                var motion = source.At(time);
                Remaining(source.Spec.Rings.Length);
                Camera(source, motion);
                background?.SetShaderParameter("focus", Project(motion.Position) / bounds);
            }
        }
        QueueRedraw();
    }

    private double Freedom() => finale is { } item ? Ease((time - item.Time) / 2.4) : 0;
    private static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static double Pulse(MusicalMark[] marks, double time)
    {
        int low = 0, high = marks.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (marks[middle].Time <= time) low = middle + 1;
            else high = middle;
        }
        return low == 0 ? 0 : Math.Exp(-(time - marks[low - 1].Time) * 7);
    }

    private void Tint()
    {
        bool fixedSol = replay?.Spec.SolEnvelopeRadius is not null;
        if (GetChildCount() > 0 && GetChild(0) is ColorRect plane)
        {
            plane.Material = fixedSol ? null : background;
            plane.Color = fixedSol ? new Color("#090506") : Colors.White;
        }
        (Color[] Colors, Color Glow) shades = fixedSol
            ? ([new("#a14124"), new("#812920"), new("#c26939")], new("#542314"))
            : visual.Theme switch
        {
            "emerald" => ([new("#68dbab"), new("#afffd3"), new("#64aedc")], new("#37a581")),
            "night" => ([new("#6e84fc"), new("#92cafc"), new("#ad8dff")], new("#5e78ce")),
            "obsidian" => ([new("#f9a075"), new("#ba83e1"), new("#e2baff")], new("#734390")),
            _ => ([new("#9d76ff"), new("#ef79cb"), new("#7bb1ff")], new("#8250d9"))
        };
        (palette, glow) = shades;
        background?.SetShaderParameter("tint", glow);
        background?.SetShaderParameter("size_px", bounds);
    }

    public override void _Draw()
    {
        if (replay is not { } source)
            return;
        var motion = source.At(time);
        int initial = source.Spec.Bands?.Layers.Sum() ?? source.Spec.Rings.Length;
        int remaining = Remaining(initial);
        Camera(source, motion);
        double pulse = Math.Exp(-(time - lastRemoval) * 5);
        var (near, far) = VisibleRings(source);
        float hud = finale is { } end ? (float)(1 - Ease((time - end.Time - 0.44) / 2.2)) : 1;
        if (visual.Counter != "none")
            Counter(remaining, initial, (float)pulse, hud);
        if (source.Spec.DisplayLayers is null)
            PaintRings(source, near, far);
        if (source.Spec.BreakCavernRings && source.Spec.Variant == Variant.Cavern)
            PaintCavernFractures(source);
        if (source.Spec.SolEnvelopeRadius is null)
        {
            PaintRelease(source);
            PaintEffects();
        }
        PaintBall(source, motion);
        if (diagnostics)
        {
            if (visual.SafeZone)
                DrawRect(new Rect2(bounds * new Vector2(0.08f, 0.09f), bounds * new Vector2(0.77f, 0.70f)),
                    new Color(0.58f, 0.8f, 1, 0.56f), false, unit, true);
            string detail = $"{time:0.000} s  •  v {motion.Velocity.Length:0.0}  •  {remaining} actifs";
            DrawString(font, new(bounds.X * 0.07f, bounds.Y * 0.1f), detail, fontSize: Math.Max(9, (int)(28 * unit)),
                modulate: new Color("#cfbcff"));
        }
        if (!string.IsNullOrWhiteSpace(visual.Hook) && time < 5)
        {
            int size = Math.Max(8, (int)(38 * unit));
            float width = font.GetStringSize(visual.Hook, fontSize: size).X;
            DrawString(font, new((bounds.X - width) / 2, bounds.Y * 0.155f), visual.Hook, fontSize: size,
                modulate: new Color(0.92f, 0.88f, 1, (float)Math.Min(1, (5 - time) / 0.5)));
        }
    }

    private int Remaining(int initial)
    {
        int low = 0, high = counters.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (counters[middle].Time <= time) low = middle + 1;
            else high = middle;
        }
        lastRemoval = low == 0 ? -10 : counters[low - 1].Time;
        return low == 0 ? initial : counters[low - 1].Count;
    }

    private void Camera(Replay source, Motion motion)
    {
        if (source.Spec.SolEnvelopeRadius is not null)
        {
            camera = Vec.Zero;
            center = bounds * 0.5f;
            scale = (float)(bounds.X * 0.21 / source.Spec.Rings[0].Inner);
            return;
        }
        if (source.Spec.Variant == Variant.Sol)
        {
            double frame = Math.Min(time * 60, solView.Length - 1);
            int left = (int)frame, right = Math.Min(left + 1, solView.Length - 1);
            double view = solView[left] + (solView[right] - solView[left]) * (frame - left);
            camera = Vec.Zero;
            center = bounds * 0.5f;
            scale = (float)(bounds.X * 0.45 / view);
            return;
        }
        if (source.Spec.BreakCavernRings)
        {
            CameraCavern(source, motion);
            return;
        }
        if (source.Spec.DisplayLayers is not null)
        {
            CameraBands(source, motion);
            return;
        }
        double radius = source.Spec.Rings[^1].Outer;
        double reference = Math.Min(radius + 15, 128) + Math.Max(0, radius - 128) *
            Ease(time / Math.Max(1, source.Spec.Duration * 0.86)) * (radius < 900 ? 1 : 0.07);
        double visibleRadius = Math.Max(reference, motion.Position.Length * 1.28 + 22);
        var escaped = finale is { } item && time >= item.Time;
        if (escaped)
        {
            double age = time - finale!.Time;
            double follow = Ease(age / 1.5) * 0.91;
            camera = source.At(Math.Max(finale.Time, time - 0.12)).Position * follow;
            double zoomAfter = radius * (1.36 - 0.26 * Ease(age / 3.3));
            double exitRadius = Math.Max(105, Math.Max((motion.Position - camera).Length * 1.42 + 35, zoomAfter));
            visibleRadius += (exitRadius - visibleRadius) * Ease(age / 0.9);
        }
        else
            camera = Vec.Zero;
        scale = (float)(bounds.X * 0.411 / visibleRadius * Math.Clamp(visual.Zoom, 0.80, 1.13));
        center = bounds * new Vector2(0.49f, 0.455f);
        if (time - lastRemoval is >= 0 and < 0.33)
        {
            double age = time - lastRemoval;
            float amount = unit * (float)(Math.Clamp(visual.Shake, 0, 1.5) * 6 * Math.Exp(-age * 15));
            center += new Vector2(Mathf.Sin((float)age * 102), Mathf.Cos((float)age * 76)) * amount;
        }
    }

    private static double[] SolView(Replay source)
    {
        const int fps = 60;
        var view = new double[(int)Math.Ceiling(source.Spec.Duration * fps) + 1];
        double nominal = source.Spec.Rings[0].Inner * (source.Spec.SolConstantSpeed ? 2.70 : 1.52);
        double safety = source.Spec.BallRadius * 1.28 + source.Spec.MaximumSpeed / fps;
        for (int frame = 0; frame < view.Length; frame++)
        {
            var p = source.At(Math.Min(source.Spec.Duration, frame / (double)fps)).Position;
            view[frame] = Math.Max(nominal, Math.Max(Math.Abs(p.X), Math.Abs(p.Y) * 0.5625) + safety);
        }

        double outward = Math.Exp(-1.4 / fps), inward = Math.Exp(-0.83 / fps);
        // Work backward from excursions so playback and random seeks share the same anticipation.
        for (int i = view.Length - 2; i >= 0; i--)
            view[i] = Math.Max(view[i], view[i + 1] * outward);
        for (int i = 1; i < view.Length; i++)
            view[i] = Math.Max(view[i], view[i - 1] * inward);
        return view;
    }

    private void CameraCavern(Replay source, Motion motion)
    {
        scale = (float)(bounds.X * 0.38 / source.Spec.Rings[0].Inner * Math.Clamp(visual.Zoom, 0.80, 1.13));
        center = bounds * 0.5f;
        var tracked = (motion.Position * 0.4 + source.At(Math.Max(0, time - 0.06)).Position * 0.3 +
            source.At(Math.Max(0, time - 0.12)).Position * 0.2 + source.At(Math.Max(0, time - 0.18)).Position * 0.1);
        double halfWidth = bounds.X / (2 * scale), halfHeight = bounds.Y / (2 * scale);
        double Follow(double aim, double position, double extent)
        {
            double deadZone = extent * 0.64;
            double excess = Math.Max(0, Math.Abs(aim) - deadZone);
            double pan = Math.CopySign(excess * Ease(excess / (extent * 0.32)), aim);
            double margin = extent - source.Spec.BallRadius * 1.8;
            return Math.Clamp(pan, position - margin, position + margin);
        }
        camera = new(Follow(tracked.X, motion.Position.X, halfWidth), Follow(tracked.Y, motion.Position.Y, halfHeight));
    }

    private void CameraBands(Replay source, Motion motion)
    {
        var rings = source.Spec.Rings;
        bool cavern = source.Spec.Variant == Variant.Cavern;
        double margin = cavern ? rings[0].Inner : 13;
        double reference = rings[0].Outer + margin;
        double pursuitTime = cavern && finale is { } escape ? Math.Min(time, escape.Time) : time;
        foreach (var item in source.Events)
        {
            if (item.Time > pursuitTime) break;
            if (item.Kind is EventKind.BandExit or EventKind.BandCleared or EventKind.CavernPass &&
                item.RingId + 1 < rings.Length)
            {
                int next = item.RingId + 1;
                double start = rings[item.RingId].Outer + margin;
                double end = rings[next].Outer + margin;
                reference = Math.Max(reference, start + (end - start) * Ease((pursuitTime - item.Time) / 2.6));
            }
        }
        center = bounds * new Vector2(0.50f, 0.49f);
        camera = Vec.Zero;
        if (finale is { } endEvent && time >= endEvent.Time)
        {
            double age = time - endEvent.Time;
            reference = (cavern ? reference : rings[^1].Outer + margin) / (1 - 0.25 * Ease(age / 2));
            camera = (motion.Position - endEvent.Position) * (0.78 * Ease(age / 2.0));
        }
        double keepInFrame = (motion.Position - camera).Length + (cavern ? 6 : 11);
        scale = (float)(bounds.X * 0.465 / Math.Max(keepInFrame, reference / Math.Clamp(visual.Zoom, 0.80, 1.13)));
    }

    private void UpdateBands(Replay source, double beat)
    {
        if (bandMaterial is null || bounds.X <= 0 || bounds.Y <= 0)
            return;
        var gate = source.GateAt(time);
        bool cavern = source.Spec.Variant == Variant.Cavern;
        bool breaks = source.Spec.BreakCavernRings;
        double freedom = Freedom();
        int totalRings = source.Spec.Rings.Length;
        int start = breaks ? totalRings - Remaining(totalRings) : 0;
        int count = Math.Min(bandShapes.Length, totalRings - start);
        if (bandPlane is not null)
            bandPlane.Visible = count > 0;
        if (count == 0)
            return;
        var passage = breaks ? source.Spec.CavernWall(start).Aperture(time) : default;
        for (int i = 0; i < count; i++)
        {
            int index = start + i;
            var ring = source.Spec.Rings[index];
            double angle = breaks ? Geometry.Wrapped(passage.Center) :
                cavern ? Geometry.Wrapped(ring.Angle(time)) : gate?.Band == i ? gate.Angle : 0;
            double width = breaks ? passage.Width : cavern ? ring.Width(time) : gate?.Band == i ? gate.Width(time) : 0;
            bandShapes[i] = new((float)ring.Inner * scale, (float)ring.Outer * scale,
                (float)angle, (float)width);
            Color shade = visual.Theme switch
            {
                "night" => new Color("#637dff").Lerp(new Color("#6fe6ef"), (float)index / Math.Max(1, totalRings - 1)),
                "emerald" or "obsidian" => palette[index % palette.Length],
                _ => new Color("#9a5ef7").Lerp(new Color("#638af1"), (float)index / Math.Max(1, totalRings - 1))
            };
            shade = shade.Lerp(new("#75b9ff"), (float)freedom * 0.44f);
            int layers = source.Spec.CavernLayers is { } total ? total / totalRings + (index < total % totalRings ? 1 : 0)
                : source.Spec.Bands!.Layers[i];
            bandColors[i] = new(shade.R, shade.G, shade.B, layers);
        }
        var release = releases.LastOrDefault(item => item.Time <= time);
        bandMaterial.SetShaderParameter("size_px", bounds);
        bandMaterial.SetShaderParameter("origin_px", Project(Vec.Zero));
        bandMaterial.SetShaderParameter("band_count", count);
        bandMaterial.SetShaderParameter("cavern", cavern);
        bandMaterial.SetShaderParameter("shape", bandShapes);
        bandMaterial.SetShaderParameter("tone", bandColors);
        bandMaterial.SetShaderParameter("energy", (float)(beat * Math.Clamp(visual.MusicMotion, 0, 1.5)));
        bandMaterial.SetShaderParameter("glow", (float)visual.Glow);
        bandMaterial.SetShaderParameter("wave_strength", (float)Math.Clamp(visual.Wave, 0, 1.5));
        bandMaterial.SetShaderParameter("release_px", release is null ? Vector2.Zero : Project(release.Position));
        bandMaterial.SetShaderParameter("release_age", release is null ? -5f : (float)(time - release.Time));
        bandMaterial.SetShaderParameter("release_final", release?.Kind == EventKind.FinalEscape ? 1f : 0f);
    }

    private Vector2 Project(Vec point) => center + new Vector2((float)(point.X - camera.X), (float)(point.Y - camera.Y)) * scale;
    private static Color Alpha(Color color, float alpha) => new(color.R, color.G, color.B, Mathf.Clamp(alpha, 0, 1));

    private (int First, int Last) VisibleRings(Replay source)
    {
        int first = 0, last = source.Spec.Rings.Length;
        if (source.Spec.Variant == Variant.Sol)
            return (last - Remaining(last), last);
        if (last < 200)
            return (first, last);
        double lowRadius = Math.Max(0, camera.Length - bounds.Length() / (2 * scale));
        double highRadius = camera.Length + bounds.Length() / (2 * scale);
        var rings = source.Spec.Rings;
        while (first < last && rings[first].Outer < lowRadius) first++;
        while (last > first && rings[last - 1].Inner > highRadius) last--;
        return (first, last);
    }

    private void PaintRings(Replay source, int first, int last)
    {
        var rings = source.Spec.Rings;
        var origin = Project(Vec.Zero);
        float lastRadius = -1_000;
        bool sol = source.Spec.Variant == Variant.Sol;
        bool fixedSol = source.Spec.SolEnvelopeRadius is not null;
        float visibleCorner = bounds.Length() / 2;
        int piecesAllowed = 320;
        for (int i = first; i < last && piecesAllowed > 0; i++)
        {
            var ring = sol ? source.SolWall(i, time) : rings[i];
            var color = palette[i % palette.Length];
            float radius = (float)(ring.Radius * scale);
            if (sol)
            {
                if (ring.Inner * scale > visibleCorner)
                    break;
                color = Alpha(color.Lightened(i == first ? 0.24f : 0.04f), i == first ? 1 : 0.75f);
            }
            if (radius < 1 || (!sol && radius - lastRadius < 1.75f * unit && i != last - 1))
                continue;
            float fade = 1;
            if (retired.TryGetValue(ring.Id, out var item))
            {
                var age = time - item.Time;
                if (age >= 0.53)
                    continue;
                if (age >= 0)
                    fade = (float)Math.Pow(1 - age / 0.53, 2.2);
            }
            if (ring.ChainCount > 0)
                color = color.Lightened(.24f);
            float stroke = sol
                ? (float)Math.Clamp(ring.Thickness * scale * visual.RingWidth, unit, unit * (i == first ? 5.5 : 3.4))
                : (float)Math.Clamp(ring.Thickness * scale * visual.RingWidth, unit * 0.85, unit * 4.8);
            if (fixedSol)
            {
                stroke = Math.Max(1, (float)(ring.Thickness * scale));
                if (i == first)
                    color = new Color("#eda15f");
            }
            else if (source.Spec.SolConstantSpeed && rings.Length > 1)
            {
                int neighbor = i == 0 ? 1 : i - 1;
                stroke = (float)(0.5 * Math.Abs(rings[i].Radius - rings[neighbor].Radius) * scale);
            }
            double opening = ring.Width(time);
            double start = ring.Angle(time) + opening / 2;
            int arcs = ring.Double ? 2 : 1;
            double arc = Math.Tau / arcs - opening;
            int segments = Math.Clamp((int)(radius * arc / 8.5), 14, 244);
            for (int part = 0; part < arcs; part++)
            {
                float begin = (float)(start + part * Math.Tau / arcs), end = (float)(begin + arc);
                if (visual.Glow > 0.01)
                {
                    float glowWidth = fixedSol ? Math.Min(1.35f * unit, stroke * 0.4f)
                        : source.Spec.SolConstantSpeed ? Math.Min(7 * unit, stroke * 0.30f) : 7 * unit;
                    DrawArc(origin, radius, begin, end, segments, Alpha(color, (float)visual.Glow * 0.13f * fade), stroke + glowWidth, true);
                }
                DrawArc(origin, radius, begin, end, segments, Alpha(color, 0.83f * fade), stroke, true);
                if (ring.ChainCount > 0)
                {
                    var endPoint = origin + Vector2.FromAngle(end) * radius;
                    DrawCircle(endPoint, 2.9f * unit, Alpha(color.Lightened(0.32f), fade), true, -1, true);
                }
            }
            lastRadius = radius;
            piecesAllowed -= arcs;
        }
    }

    private void PaintBall(Replay source, Motion motion)
    {
        var point = Project(motion.Position);
        float freedom = (float)Freedom();
        float size = (float)(source.Spec.BallRadius * scale);
        if (source.Spec.SolEnvelopeRadius is not null)
        {
            DrawCircle(point, size + 1.6f * unit, new Color(1, 0.60f, 0.34f, 0.18f), true, -1, true);
            DrawCircle(point, size, new Color("#ffdda9"), true, -1, true);
            return;
        }
        if (!source.Spec.BreakCavernRings)
            size = Math.Clamp(size, (4.2f + 2.3f * freedom) * unit, 12 * unit);
        const int steps = 21;
        var trail = point;
        for (int i = 1; i <= steps && visual.Trail > 0.01; i++)
        {
            double offset = i * (0.0095 + 0.014 * freedom) * Math.Clamp(motion.Velocity.Length / 124, 0.68, 1.52)
                * Math.Clamp(visual.Trail, 0, 1.6);
            var previous = Project(source.At(Math.Max(0, time - offset)).Position);
            float factor = 1 - (float)i / (steps + 1);
            DrawLine(trail, previous, Alpha(palette[0].Lerp(palette[1], 1 - factor), factor * factor * 0.78f),
                Math.Max(unit, size * factor * (source.Spec.BreakCavernRings ? 0.43f : 0.82f)), true);
            trail = previous;
        }
        float bloom = (float)Math.Clamp(visual.Glow, 0, 1.5);
        for (int i = 6; i > 0 && bloom > 0; i--)
            DrawCircle(point, size + i * unit * 2.9f, Alpha(palette[2].Lightened(0.18f), bloom * (.070f - i * .008f)), true, -1, true);
        DrawCircle(point, size + unit, new Color("#aba2ff"), true, -1, true);
        DrawCircle(point, size * 0.88f, new Color("#fcf6ff"), true, -1, true);
    }

    private void PaintCavernFractures(Replay source)
    {
        foreach (var item in releases)
        {
            double age = time - item.Time;
            if (age < 0) break;
            if (age >= 0.62) continue;
            var ring = source.Spec.CavernWall(item.RingId);
            var gap = ring.Aperture(item.Time);
            var color = palette[item.RingId % palette.Length].Lerp(palette[2], 0.32f);
            var random = new RandomStream(source.Spec.Seed ^ (ulong)(item.Tick + item.RingId));
            const int pieces = 76;
            double arc = Math.Tau - gap.Width;
            for (int i = 0; i < pieces; i++)
            {
                double angle = gap.Center + gap.Width / 2 + arc * (i + random.Between(0.10, 0.90)) / pieces;
                double radius = random.Between(ring.Inner, ring.Outer) + age * random.Between(4, 28);
                var location = Project(Vec.Polar(radius, angle));
                var sliver = Vector2.FromAngle((float)(angle + Math.PI / 2 + age * random.Between(-5, 5))) *
                    (float)(random.Between(0.25, 0.59) * ring.Radius * arc / pieces * scale);
                float opacity = (float)Math.Pow(1 - age / 0.62, 1.7);
                DrawLine(location - sliver, location + sliver, Alpha(color, opacity * 0.88f),
                    (float)random.Between(1.0, 3.8) * unit, true);
            }
        }
    }

    private void PaintRelease(Replay source)
    {
        if (finale is not { } item || time < item.Time)
            return;
        double age = time - item.Time;
        Vector2 anchor = Project(item.Position);
        for (int i = 0; i < 4; i++)
        {
            double phase = age - i * 0.15;
            if (phase <= 0 || phase >= 3.6)
                continue;
            float radius = (float)(phase * (166 + i * 21) + 10) * unit;
            float opacity = (float)(Ease(phase / 0.23) * Math.Pow(1 - phase / 3.6, 2)) * .38f;
            DrawArc(anchor, radius, 0, Mathf.Tau, 144, Alpha(palette[i % 3], opacity), (4 - i * .65f) * unit, true);
        }
        float complete = (float)Freedom();
        const int flecks = 34;
        for (int i = 0; i < flecks; i++)
        {
            var random = new RandomStream((ulong)(i + 700));
            double delay = random.Between(0, 0.4);
            double flow = (age + delay + i * 0.059) % 1.45;
            var trailing = source.At(Math.Max(item.Time, time - flow * 0.58)).Position;
            var scatter = Vec.Polar(random.Between(4, 35) * flow, random.Between(0, Math.Tau));
            float opacity = (float)(Math.Sin(Math.PI * flow / 1.45) * random.Between(0.18, 0.59)) * complete;
            DrawCircle(Project(trailing + scatter), (float)random.Between(1, 2.3) * unit,
                Alpha(palette[i % 3].Lightened(0.3f), opacity), true, -1, true);
        }
    }

    private void PaintEffects()
    {
        int first = 0, last = effects.Count;
        while (first < last)
        {
            int middle = (first + last) / 2;
            if (effects[middle].Time < time - 1.55) first = middle + 1;
            else last = middle;
        }
        for (int i = first; i < effects.Count && i - first < 48; i++)
        {
            var item = effects[i];
            double age = time - item.Time;
            if (age < 0) break;
            var color = palette[Math.Abs(item.RingId % palette.Length)];
            bool impact = item.Kind == EventKind.Impact;
            bool final = item.Kind == EventKind.FinalEscape;
            bool sol = replay?.Spec.Variant == Variant.Sol;
            double length = impact ? 0.26 : final ? 1.55 : sol ? 0.30 : 0.79;
            if (age > length) continue;
            float alpha = (float)Math.Pow(1 - age / length, 2);
            var location = Project(item.Position);
            float radius = (float)(age * (impact ? 64 * item.Intensity + 28 : final ? 365 : 148) + 4) * unit;
            DrawArc(location, radius, 0, Mathf.Tau, final ? 115 : 43, Alpha(color.Lightened(0.26f), alpha * (impact ? 0.34f : 0.64f)),
                unit * (final ? 3.0f : 1.35f), true);
            if (final)
                DrawArc(location, radius * 0.72f, 0, Mathf.Tau, 105, Alpha(palette[2], alpha * .45f), unit * 8, true);
            if (diagnostics && impact)
                DrawLine(location, location + new Vector2((float)item.Normal.X, (float)item.Normal.Y) * 32 * unit,
                    new Color("#72fdce"), 2 * unit, true);
            int count = (int)Math.Clamp((final ? 39 : impact ? 5 : sol ? 6 : 17) * visual.Particles, 0, 60);
            var rng = new RandomStream(unchecked((ulong)(item.Tick * 1307L + item.RingId * 469L + (int)item.Kind)));
            for (int j = 0; j < count; j++)
            {
                double angle = rng.Between(0, Math.Tau), velocity = rng.Between(24, final ? 244 : 132);
                var delta = Vector2.FromAngle((float)angle) * (float)(velocity * age * (1.15 - age * 0.32)) * unit;
                float width = (float)rng.Between(1, final ? 3.6 : 2.6) * unit;
                DrawCircle(location + delta, width * (0.45f + 0.55f * alpha), Alpha(color.Lightened(0.43f), alpha * .73f), true, -1, true);
            }
        }
    }

    private void Counter(int remaining, int initial, float pulse, float opacity)
    {
        // The counter stays in screen space while the camera follows the final escape.
        bool fixedSol = replay?.Spec.SolEnvelopeRadius is not null;
        var at = fixedSol ? bounds * 0.5f : replay?.Spec.Variant == Variant.Sol
            ? bounds * new Vector2(0.5f, 0.15f)
            : bounds * new Vector2(0.49f, 0.455f) - new Vector2(0, 29 * unit);
        string text = remaining.ToString(System.Globalization.CultureInfo.InvariantCulture);
        int size = Math.Max(10, (int)((fixedSol ? 66 : 73 + 7 * pulse) * unit));
        float width = font.GetStringSize(text, fontSize: size).X;
        var position = at + new Vector2(-width / 2, size * 0.31f);
        DrawString(font, position + new Vector2(0, 2 * unit), text, fontSize: size,
            modulate: new Color(0.025f, 0.018f, 0.06f, 0.76f * opacity));
        DrawString(font, position, text, fontSize: size,
            modulate: new Color(0.93f, 0.88f, 1, (0.78f + 0.17f * pulse) * opacity));
        if (visual.Counter != "progress")
            return;
        string progress = $"{(initial - remaining) * 100 / initial}%";
        int sub = Math.Max(8, (int)(24 * unit));
        DrawString(font, at + new Vector2(-font.GetStringSize(progress, fontSize: sub).X / 2, 66 * unit), progress,
            fontSize: sub, modulate: Alpha(palette[2].Lightened(0.25f), 0.72f * opacity));
    }
}
