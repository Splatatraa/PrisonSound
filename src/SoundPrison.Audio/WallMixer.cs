using SoundPrison.Core;

namespace SoundPrison.Audio;

public static partial class Mixer
{
    public static float[] RenderEnclosed(Replay replay, float[] source, AudioSettings settings,
        CancellationToken cancellation = default) => RenderWall(replay, source, settings, true, cancellation);

    private static float[] RenderWall(Replay replay, float[] source, AudioSettings settings, bool enclosed,
        CancellationToken cancellation)
    {
        int count = (int)Math.Round(replay.Spec.Duration * Music.SampleRate);
        if (source.Length < count * 2)
            throw new ArgumentException("The music must cover the whole video.");
        bool cavern = replay.Spec.Variant == Variant.Cavern;
        var profile = settings.Wall ?? WallProfile.Marked;
        var (cutoff, width, dry) = (cavern, profile) switch
        {
            (true, WallProfile.Light) => (450.0, 0.25, 0.0),
            (true, WallProfile.Marked) => (330.0, 0.25, 0.0),
            (true, WallProfile.Deep) => (260.0, 0.25, 0.0),
            (false, WallProfile.Light) => (1400.0, 0.82, 0.05),
            (false, WallProfile.Marked) => (800.0, 0.60, 0.0),
            (false, WallProfile.Deep) => (550.0, 0.45, 0.0),
            _ => throw new ArgumentOutOfRangeException(nameof(settings))
        };
        bool steep = cavern || profile != WallProfile.Light;
        var left = new LowPass(cutoff, steep ? 0.5411961 : 0.7071068);
        var right = left;
        var leftSecond = new LowPass(cutoff, 1.3065630);
        var rightSecond = leftSecond;
        var output = new float[count * 2];
        var voices = new List<Voice>(6);
        int cursor = 0, lastImpact = -Music.SampleRate;
        double openness = 0, target = 0;
        double from = 0;
        int transitionStart = 0, transitionFrames = 1;
        double open = Blend(settings.OpenSeconds);
        double close = Blend(settings.Wall is null && settings.CloseSeconds == 0.220 ? 0.240 : settings.CloseSeconds);
        bool final = false;
        for (int frame = 0; frame < count; frame++)
        {
            if (frame % 200 == 0) cancellation.ThrowIfCancellationRequested();
            while (!enclosed && cursor < replay.Events.Length && EventFrame(replay.Events[cursor]) <= frame)
            {
                var item = replay.Events[cursor++];
                if (!final)
                {
                    double next = item.Kind switch
                    {
                        EventKind.CavernEntering or EventKind.CavernPass => 0.60,
                        EventKind.CavernBlocked or EventKind.CavernReturn => 0,
                        EventKind.GateOpening => 0.08,
                        EventKind.BandExit or EventKind.FinalEscape => 1,
                        EventKind.GateClosing or EventKind.GateClosed or EventKind.BandReturn or EventKind.BandCleared => 0,
                        _ => target
                    };
                    if (cavern && next != target)
                    {
                        from = openness;
                        transitionStart = frame;
                        double seconds = item.Kind == EventKind.FinalEscape ? 0.15 :
                            next > openness ? settings.OpenSeconds : settings.CloseSeconds;
                        transitionFrames = Math.Max(1, (int)Math.Round(seconds * Music.SampleRate));
                    }
                    target = next;
                }
                final |= item.Kind == EventKind.FinalEscape;
                bool impact = item.Kind == EventKind.Impact && item.Intensity >= 0.19 &&
                    frame - lastImpact >= Music.SampleRate / 5 && !final;
                if (settings.Effects > 0 && (impact || item.Kind is EventKind.BandExit or EventKind.CavernPass or EventKind.FinalEscape))
                {
                    if (impact) lastImpact = frame;
                    if (voices.Count == 6) voices.RemoveAt(0);
                    voices.Add(new(frame, item, settings.Effects * 0.78));
                }
            }
            if (cavern)
            {
                double t = Math.Min(1, (frame - transitionStart) / (double)transitionFrames);
                openness = t == 1 ? target : from + (target - from) * (t * t * (3 - 2 * t));
            }
            else
            {
                openness += (target - openness) * (target > openness ? open : close);
                if (final && openness >= 0.999) openness = 1;
            }
            int sample = frame * 2;
            double a = source[sample], b = source[sample + 1];
            double l = left.Apply(a), r = right.Apply(b);
            if (steep)
            {
                l = leftSecond.Apply(l);
                r = rightSecond.Apply(r);
            }
            double mid = (l + r) / 2;
            l = mid + (l - mid) * width;
            r = mid + (r - mid) * width;
            double clear = dry + (1 - dry) * openness;
            l = clear == 1 ? a : l + (a - l) * clear;
            r = clear == 1 ? b : r + (b - r) * clear;
            for (int i = voices.Count - 1; i >= 0; i--)
            {
                var voice = voices[i];
                double age = (frame - voice.Frame) / (double)Music.SampleRate;
                if (age >= voice.Duration) { voices.RemoveAt(i); continue; }
                double sound = voice.Sample(age);
                l += sound * voice.Left;
                r += sound * voice.Right;
            }
            output[sample] = (float)l;
            output[sample + 1] = (float)r;
        }
        return output;
    }

    private struct LowPass
    {
        private readonly double b0, b1, a1, a2;
        private double z1, z2;

        public LowPass(double cutoff, double q)
        {
            double theta = Math.Tau * cutoff / Music.SampleRate;
            double c = Math.Cos(theta), alpha = Math.Sin(theta) / (2 * q);
            b0 = (1 - c) / (2 * (1 + alpha));
            b1 = b0 * 2;
            a1 = -2 * c / (1 + alpha);
            a2 = (1 - alpha) / (1 + alpha);
        }

        public double Apply(double x)
        {
            double y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b0 * x - a2 * y;
            return y;
        }
    }
}
