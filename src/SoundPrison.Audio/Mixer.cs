using SoundPrison.Core;

namespace SoundPrison.Audio;

public enum FilterMode { LowPass, HighShelf }
public enum WallProfile { Light, Marked, Deep }
public record AudioSettings(double Cutoff = 1200, double Dry = 0.20, double OpenSeconds = 0.060,
    double CloseSeconds = 0.220, double Effects = 0.66, FilterMode Filter = FilterMode.LowPass,
    WallProfile? Wall = null);

public static partial class Mixer
{
    public static float[] Render(Replay replay, float[] source, AudioSettings settings, CancellationToken cancellation = default)
    {
        int count = (int)Math.Round(replay.Spec.Duration * Music.SampleRate);
        if (source.Length < count * 2)
            throw new ArgumentException("The music must cover the whole video.");
        if (settings.Cutoff is < 400 or > 4500 || settings.Dry is < 0 or > 1 || settings.Effects is < 0 or > 1.5 ||
            settings.OpenSeconds is < 0.005 or > 1 || settings.CloseSeconds is < 0.005 or > 2 ||
            !new[] { settings.Cutoff, settings.Dry, settings.Effects, settings.OpenSeconds, settings.CloseSeconds }.All(double.IsFinite))
            throw new ArgumentException("Invalid audio parameters.");
        if (replay.Spec.DisplayLayers is not null)
            return RenderWall(replay, source, settings, false, cancellation);
        var output = new float[count * 2];
        var events = replay.Events;
        int e = 0, ringIndex = 0;
        var rings = replay.Spec.Rings;
        var retired = new HashSet<int>();
        double openness = 0, lowLeft = 0, lowRight = 0, depth = 0, temporaryUntil = -1;
        double open = Blend(settings.OpenSeconds), close = Blend(settings.CloseSeconds);
        bool escaped = false, nearby = false;
        var effects = new List<Voice>(8);
        int lastImpact = -Music.SampleRate;
        for (int frame = 0; frame < count; frame++)
        {
            double time = frame / (double)Music.SampleRate;
            while (e < events.Length && EventFrame(events[e]) <= frame)
            {
                var item = events[e++];
                if (item.Kind is EventKind.Crossing or EventKind.Chain)
                {
                    retired.Add(item.RingId);
                    while (ringIndex < rings.Length && retired.Contains(rings[ringIndex].Id))
                        ringIndex++;
                    temporaryUntil = time + (item.Kind == EventKind.Chain ? 0.52 : 0.30);
                }
                if (item.Kind == EventKind.FinalEscape)
                    escaped = true;
                if (item.Kind == EventKind.Impact && frame - lastImpact < Music.SampleRate / 50)
                    continue;
                if (item.Kind == EventKind.Impact)
                    lastImpact = frame;
                if (settings.Effects > 0 && (item.Kind != EventKind.Chain || item.Remaining % 2 == 0))
                {
                    if (effects.Count >= 8 && item.Kind != EventKind.Impact)
                        effects.RemoveAt(0);
                    if (effects.Count < 8)
                        effects.Add(new(frame, item, settings.Effects));
                }
            }
            if (frame % 200 == 0)
            {
                cancellation.ThrowIfCancellationRequested();
                depth = 0;
                if (ringIndex < rings.Length)
                {
                    var p = replay.At(time).Position;
                    var ring = rings[ringIndex];
                    double angular = Geometry.OpeningOffset(ring, time, p.Angle);
                    double distance = Math.Abs(ring.Inner - p.Length);
                    nearby = angular < ring.Width(time) * (nearby ? 0.72 : 0.55) &&
                        distance < replay.Spec.BallRadius * (nearby ? 10 : 8);
                    if (nearby)
                        depth = 0.42 * Math.Clamp(1 - distance / (replay.Spec.BallRadius * 10), 0, 1);
                }
            }
            double target = escaped ? 1 : time < temporaryUntil ? 0.93 : depth;
            openness += (target - openness) * (target > openness ? open : close);
            if (escaped && openness > 0.999)
                openness = 1;
            double cutoff = settings.Cutoff * Math.Pow(4_000 / settings.Cutoff, openness);
            double alpha = 1 - Math.Exp(-Math.Tau * cutoff / Music.SampleRate);
            double dry = settings.Dry + (1 - settings.Dry) * openness;
            if (settings.Filter == FilterMode.HighShelf)
                dry = 0.38 + 0.62 * dry;
            int sample = frame * 2;
            double originalL = source[sample], originalR = source[sample + 1];
            lowLeft += alpha * (originalL - lowLeft);
            lowRight += alpha * (originalR - lowRight);
            double l = (lowLeft + (originalL - lowLeft) * dry) * (1 + 0.12 * (1 - openness));
            double r = (lowRight + (originalR - lowRight) * dry) * (1 + 0.12 * (1 - openness));
            double mid = (l + r) / 2;
            l += (mid - l) * (1 - openness) * 0.18;
            r += (mid - r) * (1 - openness) * 0.18;
            for (int voice = effects.Count - 1; voice >= 0; voice--)
            {
                var sound = effects[voice];
                double age = (frame - sound.Frame) / (double)Music.SampleRate;
                if (age >= sound.Duration)
                {
                    effects.RemoveAt(voice);
                    continue;
                }
                double fx = sound.Sample(age);
                l += fx * sound.Left;
                r += fx * sound.Right;
            }
            output[sample] = (float)l;
            output[sample + 1] = (float)r;
        }
        return output;
    }

    public static int EventFrame(SimulationEvent item) => (int)Math.Round(item.Time * Music.SampleRate);
    private static double Blend(double seconds) => 1 - Math.Exp(-4.6 / (seconds * Music.SampleRate));

    private sealed class Voice
    {
        private readonly double gain, root;
        private readonly EventKind kind;
        public readonly int Frame;
        public readonly double Duration, Left, Right;

        public Voice(int frame, SimulationEvent item, double amount)
        {
            Frame = frame;
            kind = item.Kind;
            Duration = kind switch { EventKind.FinalEscape => 1.2, EventKind.Impact => 0.15, _ => 0.38 };
            gain = amount * (kind == EventKind.Impact ? 0.032 : 0.11) * (0.4 + item.Intensity * 0.6);
            root = kind switch { EventKind.FinalEscape => 52, EventKind.Impact => 380 + (item.RingId % 7) * 43, _ => 196 };
            double pan = Math.Sin(item.Position.Angle) * 0.32;
            Left = Math.Sqrt((1 - pan) / 2);
            Right = Math.Sqrt((1 + pan) / 2);
        }

        public double Sample(double time)
        {
            double attack = Math.Clamp(time / 0.012, 0, 1);
            double envelope = attack * Math.Exp(-time * 6 / Duration);
            double phase = Math.Tau * root * time;
            return gain * envelope * (Math.Sin(phase) * 0.72 + Math.Sin(phase * 2.73) * 0.21 +
                Math.Sin(phase * 5.04) * 0.07);
        }
    }
}
