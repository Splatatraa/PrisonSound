using System.Buffers.Binary;
using SoundPrison.Core;

namespace SoundPrison.Audio;

public enum Style { MelodicHouse, MelodicPhonk, Synthwave, ElectronicAmbient, InstrumentalDreamPop, LiquidDrumAndBass }

public record MusicRights(string Title, string Author, string Source, string License,
    bool? Monetization, bool? Modification, string? Attribution = null, string? Distribution = null);
public record MusicTrack(float[] Stereo, MusicalMark[] Marks, MusicRights Rights, double Bpm);

public static class Music
{
    public const int SampleRate = 48_000;
    private static readonly string[] TrackNames = ["Kick", "Bass", "Chords", "Lead", "Percussion", "Atmosphere"];
    private static readonly int[][] Harmony = [[57, 60, 64, 67], [53, 57, 60, 64], [60, 64, 67, 71], [55, 59, 62, 69]];

    public static MusicTrack Compose(ulong seed, double seconds, Style style = Style.MelodicHouse,
        Action<string, float[]>? writeStem = null, int sourceOffset = 0)
    {
        var (tempo, tone, drum) = style switch
        {
            Style.MelodicPhonk => (134, 1.24, 1.2),
            Style.Synthwave => (106, 0.83, 0.88),
            Style.ElectronicAmbient => (84, 0.72, 0.25),
            Style.InstrumentalDreamPop => (96, 0.95, 0.55),
            Style.LiquidDrumAndBass => (172, 1.12, 0.96),
            _ => (120, 1.0, 1.0)
        };
        int frames = checked((int)Math.Round(seconds * SampleRate));
        var rng = new RandomStream(seed);
        int transpose = sourceOffset + (int)(rng.Next() % 5) - 2;
        int[] motif = [2, 1, 0, 3, 2, 1, 2, 3];
        if ((rng.Next() & 1) != 0)
            (motif[2], motif[5]) = (motif[5], motif[2]);
        double beat = 60.0 / tempo;
        var mix = new float[frames * 2];
        var stems = Enumerable.Range(0, TrackNames.Length).Select(_ => new float[mix.Length]).ToArray();
        var marks = new List<MusicalMark>();
        for (int step = 0; step * beat / 2 < seconds; step++)
        {
            double time = step * beat / 2;
            int bar = step / 8;
            int within = step % 8;
            int[] chord = Harmony[bar % Harmony.Length];
            bool finale = time >= seconds - 9;
            double lift = finale ? 1.14 : time > seconds * 0.48 ? 1.0 : 0.88;
            if (step % 2 == 0)
            {
                marks.Add(new(time, within == 0 ? 2 : 1, within == 0 ? "measure" : "beat"));
                bool playKick = style != Style.LiquidDrumAndBass || within is 0 or 4 or 6;
                if (playKick)
                    Note(stems[0], frames, time, 0.31, 51, 0.28 * drum * lift, 0, Instrument.Kick, 1);
            }
            if (within == 0)
            {
                if (bar == 0 || (finale && (time - beat * 4 < seconds - 9)) || bar % 8 == 4)
                    marks.Add(new(time, 3, finale ? "finale" : "section"));
                for (int i = 0; i < chord.Length; i++)
                {
                    var pan = (i - 1.5) * 0.29;
                    Note(stems[2], frames, time + i * 0.012, beat * 4 + 0.11, Hertz(chord[i] + transpose), 0.065 * lift, pan,
                        Instrument.Pad, tone);
                }
                Note(stems[5], frames, time, beat * 4.12, Hertz(chord[3] + 12 + transpose), finale ? 0.048 : 0.023,
                    bar % 2 == 0 ? -0.47 : 0.47, Instrument.Pad, tone * 1.04);
            }
            if (step % 2 == 1 || (style == Style.Synthwave && within == 0))
                Note(stems[1], frames, time + 0.018, beat * 0.48, Hertz(chord[0] - 24 + transpose), 0.24 * lift,
                    0, Instrument.Bass, tone);
            if (within is 0 or 2 or 3 or 5 or 6 || (finale && within == 7))
            {
                int note = chord[motif[(within + (bar / 4) % 2) % motif.Length]] + transpose + 12;
                double length = within == 0 ? beat * 1.2 : beat * 0.62;
                Note(stems[3], frames, time + 0.013, length, Hertz(note), 0.155 * lift, within % 3 * 0.17 - 0.17,
                    Instrument.Pluck, tone);
                Note(stems[3], frames, time + beat * 0.75, length * 0.85, Hertz(note), 0.028 * lift, 0.64,
                    Instrument.Pluck, tone);
            }
            if (within is 2 or 6)
                Note(stems[4], frames, time + 0.011, 0.17, 180, 0.096 * drum, -0.15, Instrument.Clap, tone);
            if (step % 2 == 1 || finale)
                Note(stems[4], frames, time + 0.009, 0.065, 6_600, randomAmount(ref rng) * drum,
                    step % 2 == 0 ? -0.38 : 0.38, Instrument.Hat, tone);
        }

        for (int frame = 0; frame < frames; frame++)
        {
            double time = frame / (double)SampleRate;
            double pulse = (time % beat) / beat;
            float duck = (float)(1 - 0.30 * Math.Exp(-pulse * 10));
            float fade = (float)Math.Clamp((seconds - time) / 0.45, 0, 1);
            for (int channel = 0; channel < 2; channel++)
            {
                int sample = frame * 2 + channel;
                stems[1][sample] *= duck;
                stems[2][sample] *= duck;
                for (int stem = 0; stem < stems.Length; stem++)
                {
                    stems[stem][sample] *= fade;
                    mix[sample] += stems[stem][sample];
                }
            }
        }
        if (writeStem is not null)
            for (int i = 0; i < stems.Length; i++)
                writeStem(TrackNames[i], stems[i]);
        return new(mix, marks.OrderBy(mark => mark.Time).ToArray(),
            new("Violet Release", "Sound Prison Studio", $"Local composition, seed {seed}", "Original synthesized composition",
                true, true), tempo);
    }

    private static double randomAmount(ref RandomStream random) => random.Between(0.023, 0.043);
    private static double Hertz(int midi) => 440 * Math.Pow(2, (midi - 69) / 12.0);
    private enum Instrument { Kick, Bass, Pad, Pluck, Clap, Hat }

    private static void Note(float[] buffer, int frames, double start, double length, double frequency,
        double volume, double pan, Instrument instrument, double tone)
    {
        int begin = (int)Math.Round(start * SampleRate);
        int count = Math.Min(frames - begin, (int)Math.Ceiling(length * SampleRate));
        double left = Math.Sqrt((1 - pan) / 2) * volume;
        double right = Math.Sqrt((1 + pan) / 2) * volume;
        uint noiseState = unchecked((uint)(begin * 747796405 + 2891336453L));
        double previousNoise = 0;
        for (int i = 0; i < count; i++)
        {
            double time = i / (double)SampleRate;
            double omega = Math.Tau * frequency * time;
            double envelope = Math.Min(1, time / (instrument == Instrument.Pad ? 0.16 : 0.008)) *
                Math.Clamp((length - time) / (instrument == Instrument.Pad ? 0.21 : 0.045), 0, 1);
            noiseState = unchecked(noiseState * 1664525 + 1013904223);
            double noise = noiseState / (double)uint.MaxValue * 2 - 1;
            double value = instrument switch
            {
                Instrument.Kick => Math.Sin(omega + 7.5 * (1 - Math.Exp(-time * 67))) * Math.Exp(-time * 12),
                Instrument.Bass => (Math.Sin(omega) * 0.76 + Math.Sin(omega * 2) * 0.15 +
                    Math.Sin(omega * 3) * .09 * tone) * Math.Exp(-time * 2),
                Instrument.Pad => Math.Sin(omega) * 0.42 + Math.Sin(omega * 1.003) * 0.27 +
                    Math.Sin(omega * 2.001) * 0.12 + Math.Sin(omega * 3) * 0.065 * tone,
                Instrument.Pluck => Math.Sin(omega + Math.Sin(2 * omega) * 0.8 * tone * Math.Exp(-time * 12)) *
                    Math.Exp(-time * 5.2) + Math.Sin(omega * 2.003) * 0.13 * Math.Exp(-time * 16),
                Instrument.Clap => (0.65 * (noise - previousNoise * 0.62) + 0.35 * Math.Sin(omega)) *
                    Math.Exp(-time * 29) * (0.6 + 0.4 * Math.Abs(Math.Sin(time * 920))),
                _ => (noise - previousNoise * 0.88) * Math.Exp(-time * 49)
            };
            previousNoise = noise;
            buffer[(begin + i) * 2] += (float)(value * left * envelope);
            buffer[(begin + i) * 2 + 1] += (float)(value * right * envelope);
        }
    }

    public static void WriteWav(string path, float[] stereo)
    {
        using var file = File.Create(path);
        using var writer = new BinaryWriter(file);
        // IEEE float stereo, with a fact chunk for readers that require it.
        writer.Write("RIFF"u8);
        writer.Write(checked(48 + stereo.Length * 4));
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)3);
        writer.Write((short)2);
        writer.Write(SampleRate);
        writer.Write(SampleRate * 8);
        writer.Write((short)8);
        writer.Write((short)32);
        writer.Write("fact"u8);
        writer.Write(4);
        writer.Write(stereo.Length / 2);
        writer.Write("data"u8);
        writer.Write(checked(stereo.Length * 4));
        writer.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(stereo.AsSpan()));
    }

    public static float[] ReadRawStereo(string path)
    {
        return ReadSamples(File.ReadAllBytes(path));
    }

    public static float[] ReadFloatWav(string path)
    {
        using var file = File.OpenRead(path);
        using var reader = new BinaryReader(file);
        if (reader.ReadUInt32() != 0x46464952)
            throw new InvalidDataException("A mastering WAV must use RIFF.");
        reader.ReadUInt32();
        if (reader.ReadUInt32() != 0x45564157)
            throw new InvalidDataException("Invalid WAVE header.");
        while (file.Position + 8 <= file.Length)
        {
            uint label = reader.ReadUInt32();
            int size = reader.ReadInt32();
            if (size < 0 || size > file.Length - file.Position)
                throw new InvalidDataException("Truncated WAV chunk.");
            if (label == 0x61746164)
                return ReadSamples(reader.ReadBytes(size));
            file.Position += size + (size & 1);
        }
        throw new InvalidDataException("WAV contains no sample data.");
    }

    private static float[] ReadSamples(byte[] bytes)
    {
        if (bytes.Length % 8 != 0)
            throw new InvalidDataException("Incomplete frame in decoded stereo audio.");
        var pcm = new float[bytes.Length / 4];
        for (int i = 0; i < pcm.Length; i++)
            pcm[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * 4, 4));
        if (pcm.Length == 0 || pcm.Any(sample => !float.IsFinite(sample)) || pcm.Max(Math.Abs) < 0.00001)
            throw new InvalidDataException("The selected audio is empty, silent or invalid.");
        return pcm;
    }
}
