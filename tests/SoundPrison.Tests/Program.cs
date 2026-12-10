using System.Buffers.Binary;
using System.Diagnostics;
using SoundPrison.Audio;
using SoundPrison.Core;
using SoundPrison.Pipeline;

var cases = new (string Name, Action Run)[]
{
    ("frontal collision and analytic contact", Frontal),
    ("unobstructed passage and final escape", Passage),
    ("undersized and overlapping geometry", InvalidGeometry),
    ("radial edge and rotating geometry", Corner),
    ("multiple crossings in a single tick", Fast),
    ("chained removal and reserved finale", Chain),
    ("deterministic replay and parallel selection", Determinism),
    ("sample clock and reproducible music", Audio),
    ("band cycles, safe closure and wall audio", Bands),
    ("continuous cavern, missed openings, returns and timed wall audio", Cavern),
    ("missed gate and return preserve the layer count", BandReturn),
    ("transactional Windows SQLite index", Database),
    ("format contract", Format),
    ("seed corpus and all seven variants", () => Corpus(args.Contains("--stress") ? 5000 : 500))
};
int failed = 0;
foreach (var test in cases)
{
    try { test.Run(); Console.WriteLine($"PASS {test.Name}"); }
    catch (Exception error) { failed++; Console.Error.WriteLine($"FAIL {test.Name}: {error}"); }
}
if (args.Contains("--media"))
{
    try { await Media(); Console.WriteLine("PASS 65-second H.264/AAC clock"); }
    catch (Exception error) { failed++; Console.Error.WriteLine($"FAIL H.264/AAC clock: {error}"); }
}
if (args.Contains("--resume"))
{
    try { await Resume(); Console.WriteLine("PASS paused render and recovered export"); }
    catch (Exception error) { failed++; Console.Error.WriteLine($"FAIL paused render: {error}"); }
}
return failed == 0 ? 0 : 1;

static void Require(bool isTrue, string message)
{
    if (!isTrue) throw new InvalidOperationException(message);
}

static SimulationSpec Setup(params Ring[] rings) => new()
{
    Seed = 80, Position = Vec.Zero, Velocity = new(25, 0), BallRadius = 1, Duration = 0.65,
    Restitution = 1, Friction = 0, MinimumSpeed = 0, MaximumSpeed = 25000, Rings = rings
};

static void Frontal()
{
    var spec = Setup(new Ring(0, 10, 2, Math.PI, 0, 0.8));
    var replay = Physics.Run(spec);
    Require(replay.Events.Length == 1, "Expected one reflection.");
    var item = replay.Events[0];
    Require(item.Kind == EventKind.Impact && Math.Abs(item.Time - 0.32) < 0.00002, "Wrong analytic collision time.");
    Require(replay.At(0.5).Velocity.X < 0 && item.Normal.X < -0.99, "Incorrect reflection normal.");
}

static void Passage()
{
    var replay = Physics.Run(Setup(new Ring(8, 10, 2, 0, 0, 0.8)));
    Require(replay.Events.Select(item => item.Kind).SequenceEqual([EventKind.Crossing, EventKind.FinalEscape]),
        "Expected a crossing and a final escape.");
    Require(Math.Abs(replay.Events[0].Time - 0.48) < 0.00002 && replay.Events[0].Remaining == 0,
        "Passage must clear the outer obstacle with the entire ball.");
}

static void InvalidGeometry()
{
    foreach (var spec in new[]
    {
        Setup(new Ring(1, 10, 2, 0, 0, 0.06)),
        Setup(new Ring(1, 10, 2, 0, 0, 0.7), new Ring(2, 12, 2, 0, 0, 0.7)),
        Setup(new Ring(1, 10, 2, 0, 0, 0.7)) with { BallRadius = double.NaN }
    })
    {
        bool rejected = false;
        try { spec.Validate(); }
        catch (ArgumentException) { rejected = true; }
        Require(rejected, "Unsafe geometry was accepted.");
    }
}

static void Corner()
{
    var ring = new Ring(4, 10, 2, 0.11, 0.53, 0.62, Breathing: 0.02, Wobble: .01, WobbleRate: 1.8);
    var replay = Physics.Run(Setup(ring) with { Velocity = Vec.Polar(31, 0.02), Duration = 0.40 });
    Require(replay.Events.Any(item => item.Kind == EventKind.Impact), "A near-edge trajectory passed the rotating side.");
    var impact = replay.Events.First(item => item.Kind == EventKind.Impact);
    Require(Math.Abs(impact.Normal.Y) > 0.2, "Opening edge should have a non-radial normal.");
    VerifySamples(replay);
}

static void Fast()
{
    var replay = Physics.Run(Setup(new Ring(0, 10, 2, 0, 0.4, 1),
        new Ring(1, 16, 2, 0, -0.34, 1), new Ring(2, 23, 2, 0, 0.41, 1))
        with { Velocity = new(12000, 0), Duration = 0.01 });
    var crossings = replay.Events.Where(item => item.Kind == EventKind.Crossing).ToArray();
    Require(crossings.Length == 3 && crossings.All(item => item.Tick == 0), "Continuous solver lost fast crossings.");
    Require(crossings.Select(item => item.Remaining).SequenceEqual([2, 1, 0]), "Wrong countdown.");
}

static void Chain()
{
    var spec = Setup(new Ring(20, 10, 2, 0, 0, 1, ChainCount: 3), new Ring(21, 17, 2, Math.PI, 0, 1),
        new Ring(22, 24, 2, 0, 0, 1)) with { Velocity = new(40, 0), Duration = 1 };
    var replay = Physics.Run(spec);
    Require(replay.Events.Select(item => item.Kind).SequenceEqual([EventKind.Crossing, EventKind.Chain,
        EventKind.Crossing, EventKind.FinalEscape]), "The last ring must remain physical until its valid crossing.");
    Require(replay.Events[1].CauseId == 20 && replay.Events[1].RingId == 21, "Missing chain provenance.");
}

static void Determinism()
{
    var marks = Enumerable.Range(0, 130).Select(i => new MusicalMark(i / 2.0, i % 4 == 0 ? 2 : 1)).ToArray();
    var options = new SearchOptions(44, 80, 14, 65, Workers: 1, StrictTiming: false);
    var single = Search.Find(options, marks);
    var parallel = Search.Find(options with { Workers = 4 }, marks);
    Require(single.Selected.Length > 0, "Default candidates yielded no valid trajectories.");
    Require(single.Selected.Select(item => item.Seed).SequenceEqual(parallel.Selected.Select(item => item.Seed)),
        "Parallelism changes selection.");
    var config = single.Selected[0].Spec;
    var one = Physics.Run(config);
    var two = Physics.Run(config);
    Require(one.Hash() == two.Hash(), "Replay hashes differ.");
    one.Validate();
    VerifySamples(one);
}

static void VerifySamples(Replay replay)
{
    bool breaks = replay.Spec.BreakCavernRings;
    var removed = replay.Events.Where(item => item.Kind is EventKind.Crossing or EventKind.Chain ||
            breaks && item.Kind is EventKind.CavernPass or EventKind.FinalEscape)
        .ToDictionary(item => item.RingId, item => item.Time);
    Require(replay.Events.All(item => item.Remaining >= 0), "Negative ring count.");
    for (double t = 0; t < replay.Spec.Duration; t += 0.00123)
    {
        var p = replay.At(t).Position;
        Require(p.Finite, "Nonfinite position.");
        var rho = p.Length;
        var gate = replay.GateAt(t);
        foreach (var ring in replay.Spec.Rings)
        {
            double radius = replay.Spec.BallRadius;
            if (breaks && ring.Id > 0 && (!removed.TryGetValue(ring.Id - 1, out double previous) || previous > t))
                break;
            if (rho < ring.Inner - radius || rho > ring.Outer + radius ||
                removed.TryGetValue(ring.Id, out double gone) && gone <= t)
                continue;
            double opening = replay.Spec.Bands is null ? ring.Width(t) : gate?.Band == ring.Id ? gate.Width(t) : 0;
            double center = replay.Spec.Bands is null ? ring.Angle(t) : gate?.Band == ring.Id ? gate.Angle : 0;
            if (breaks)
            {
                var cut = replay.Spec.CavernWall(ring.Id).Aperture(t);
                opening = cut.Width;
                center = cut.Center;
            }
            int gaps = ring.Double ? 2 : 1;
            // Independent obstacle sampling over the solid interior (including its edges).
            for (int gap = 0; gap < gaps; gap++)
            for (int k = 0; k <= 128; k++)
            {
                double angle = center + gap * Math.Tau / gaps + opening / 2 +
                    (Math.Tau / gaps - opening) * k / 128;
                var axis = Vec.Polar(1, angle);
                var point = axis * Math.Clamp(Vec.Dot(p, axis), ring.Inner, ring.Outer);
                Require((p - point).Length >= radius * 0.99999, $"Overlap at ring {ring.Id}, {t:F6}s.");
            }
        }
    }
}

static void Audio()
{
    const double seconds = 1;
    var spec = Setup(new Ring(0, 10, 2, 0, 0, 1)) with { Duration = seconds };
    var replay = Physics.Run(spec);
    var first = Music.Compose(63, seconds);
    var second = Music.Compose(63, seconds);
    Require(first.Stereo.SequenceEqual(second.Stereo), "Seed does not determine the rendered score.");
    var mix = Mixer.Render(replay, first.Stereo, new AudioSettings(Effects: 0));
    Require(mix.Length == Music.SampleRate * 2 && mix.All(float.IsFinite), "PCM length or numerical stability.");
    int last = mix.Length - 500;
    Require(mix.AsSpan(last).SequenceEqual(first.Stereo.AsSpan(last)), "Final clearing changes the original playhead or signal.");
    var mark = replay.Events.First();
    Require(Math.Abs(Mixer.EventFrame(mark) / 48000.0 - mark.Time) <= 0.5 / 48000, "Sample rounding error.");
}

static void Bands()
{
    var config = Search.Generate(new(Variant: Variant.Bands), 32, []);
    var replay = Physics.Run(config);
    replay.Validate();
    Require(replay.Version == 2 && Physics.Run(config).Hash() == replay.Hash(), "Band replay is not deterministic.");
    Require(replay.Events.Count(item => item.Kind == EventKind.BandCleared) == 5, "Expected five confirmed enclosures.");
    var final = replay.Events.Single(item => item.Kind == EventKind.FinalEscape);
    Require(final.Time is >= 55 and <= 59 && final.Remaining == 0, "Final timing or layer count is incorrect.");
    VerifySamples(replay);
    foreach (var gate in replay.Gates!.Where(gate => gate.To < gate.From))
    {
        double radius = replay.At(gate.Tick / 240.0).Position.Length;
        var ring = config.Rings[gate.Band];
        double padding = config.BallRadius + config.MaximumSpeed / 240;
        Require(radius < ring.Inner - padding || radius > ring.Outer + padding,
            "A narrowing gate entered the reserved radial interval.");
    }

    var signal = new float[65 * Music.SampleRate * 2];
    for (int i = 0; i < signal.Length / 2; i++)
    {
        double t = i / (double)Music.SampleRate;
        signal[i * 2] = signal[i * 2 + 1] = (float)(0.2 * (Math.Sin(Math.Tau * 200 * t) + Math.Sin(Math.Tau * 3000 * t)));
    }
    double amplitude(float[] pcm, double frequency, double from)
    {
        int start = (int)(from * Music.SampleRate), length = Music.SampleRate / 5;
        double a = 0, b = 0;
        for (int i = start; i < start + length; i++)
        {
            double phase = Math.Tau * frequency * i / Music.SampleRate;
            a += Math.Sin(phase) * pcm[i * 2];
            b += Math.Cos(phase) * pcm[i * 2];
        }
        return 2 * Math.Sqrt(a * a + b * b) / length;
    }
    var mix = Mixer.Render(replay, signal, new(Effects: 0, Wall: WallProfile.Marked));
    double first = replay.Events.First(item => item.Kind == EventKind.BandExit).Time;
    double renewed = replay.Events.First(item => item.Kind == EventKind.BandCleared).Time;
    Require(amplitude(mix, 200, 1) > 0.18 && amplitude(mix, 3000, 1) < 0.005, "Marked wall lacks tonal contrast.");
    Require(amplitude(mix, 3000, first + 0.20) > 0.19 &&
        amplitude(mix, 3000, renewed + 0.42) < 0.005, "Temporary clearing or renewed occlusion failed.");
    Require(mix.AsSpan(64 * Music.SampleRate * 2).SequenceEqual(signal.AsSpan(64 * Music.SampleRate * 2)),
        "Final escape must preserve the exact source playhead and signal.");
}

static void BandReturn()
{
    var spec = Search.Generate(new(Duration: 12, Variant: Variant.Bands), 23, []);
    var tightRings = spec.Rings.Select((ring, i) => ring with { Radius = 29 + i * 18 }).ToArray();
    var retreat = Physics.Run(spec with { Rings = tightRings, Velocity = spec.Velocity * 3, MaximumSpeed = spec.MaximumSpeed * 3 });
    retreat.Validate();
    var returned = retreat.Events.First(item => item.Kind == EventKind.BandReturn);
    Require(retreat.Events.First(item => item.Kind == EventKind.BandExit).Remaining == returned.Remaining,
        "Returning through a gate consumed its layer count.");
    var early = Physics.Run(spec with { Velocity = new(0.6, 0), MinimumSpeed = 0 });
    early.Validate();
    Require(early.Events.Any(item => item.Kind == EventKind.GateClosed) &&
        early.Events.All(item => item.Remaining == spec.Bands!.Layers.Sum()), "A missed gate should close without counting.");
}

static void Cavern()
{
    var shortOptions = new SearchOptions(Candidates: 10000, Duration: 14, Variant: Variant.Cavern);
    var config = Search.Find(shortOptions, Music.Compose(63, 14).Marks).Selected.First().Spec;
    var replay = Physics.Run(config);
    replay.Validate();
    VerifySamples(replay);
    Require(replay.Version == 4 && replay.Gates is null && replay.Hash() == Physics.Run(config).Hash(),
        "Cavern replay should derive its rotating opening and be deterministic.");
    var transitions = replay.Events.Where(item => item.Kind != EventKind.Impact).ToArray();
    Require(transitions.Count(item => item.Kind == EventKind.CavernMiss) >= 2 &&
        transitions.Count(item => item.Kind == EventKind.CavernBlocked) >= 1, "The trajectory is missing its setbacks.");
    var broken = transitions.Where(item => item.Kind is EventKind.CavernPass or EventKind.FinalEscape).ToArray();
    Require(broken.Select(item => item.RingId).SequenceEqual([0, 1, 2]) &&
        broken.Select(item => item.Remaining).SequenceEqual([2, 1, 0]) &&
        replay.Events.All(item => item.Kind != EventKind.CavernReturn) &&
        broken.All(item => replay.Events.All(next => next.Time <= item.Time || next.RingId != item.RingId)),
        "Each broken circle must disappear permanently and cease collisions.");

    var wrap = Setup(new Ring(0, 10, 2, Math.PI - 0.09, 0.2, 0.8)) with
    {
        Variant = Variant.Cavern, CavernLayers = 5000, Velocity = new(-25, 0)
    };
    var pastPi = Physics.Run(wrap);
    pastPi.Validate();
    Require(pastPi.Events.Single(item => item.Kind == EventKind.FinalEscape).Position.X < -11.9,
        "The opening failed to pass across the angular seam.");
    VerifySamples(pastPi);

    var retreat = Physics.Run(wrap with
    {
        Duration = 3.5, Rings = [wrap.Rings[0] with { Phase = Math.PI, AngularSpeed = 0.01 }],
        Gravity = new Vec(20, 0)
    });
    retreat.Validate();
    Require(retreat.Events.Any(item => item.Kind == EventKind.CavernReturn) &&
        retreat.Events.All(item => item.Kind != EventKind.FinalEscape), "A temporary exit from the outer ring was treated as final.");
    VerifySamples(retreat);

    var twoRings = wrap with
    {
        BreakCavernRings = true, Duration = 3.5, Gravity = new Vec(20, 0),
        Rings = [new(0, 10, 2, Math.PI - 0.38, 0.62, 1.1), new(1, 20, 2, -Math.PI - 0.40, 0.64, 1.1)]
    };
    var fracture = Physics.Run(twoRings);
    fracture.Validate();
    var firstBreak = fracture.Events.Single(item => item.Kind == EventKind.CavernPass);
    Require(firstBreak.RingId == 0 && fracture.At(2.2).Position.Length < twoRings.Rings[0].Inner &&
        Geometry.OpeningOffset(twoRings.Rings[0], 2.2, Math.PI) > twoRings.Rings[0].GapWidth * 0.5,
        "A broken circle still blocks the ball across its former solid arc.");
    VerifySamples(fracture);

    var seam = twoRings with
    {
        Rings = [twoRings.Rings[0] with { Phase = Math.PI - 0.4, AngularSpeed = 0.10, GapWidth = 0.5 },
            twoRings.Rings[1] with { Phase = -Math.PI + 0.35, AngularSpeed = -0.10, GapWidth = 0.5 }]
    };
    var common = seam.CavernWall(0);
    Require(common.Aperture(0).Width == 0 && Math.Abs(common.Aperture(2).Width - 0.15) < 1e-8 &&
        Math.Abs(Geometry.Wrapped(common.Aperture(2).Center - Math.PI + 0.025)) < 1e-8,
        "The single opening should emerge from overlap across the angular seam.");

    var dry = new float[14 * Music.SampleRate * 2];
    for (int i = 0; i < dry.Length / 2; i++)
    {
        double t = i / (double)Music.SampleRate;
        dry[i * 2] = dry[i * 2 + 1] = (float)(0.2 * (Math.Sin(Math.Tau * 150 * t) + Math.Sin(Math.Tau * 2400 * t)));
    }
    var mixed = Mixer.Render(replay, dry, new(OpenSeconds: 0.12, CloseSeconds: 0.35, Effects: 0));
    var enclosed = Mixer.RenderEnclosed(replay, dry, new(Effects: 0));
    int Sample(double time) => (int)(time * Music.SampleRate) * 2;
    bool Equal(double from, double until) =>
        mixed.AsSpan(Sample(from), Sample(until) - Sample(from))
            .SequenceEqual(enclosed.AsSpan(Sample(from), Sample(until) - Sample(from)));
    double entering = transitions.First(item => item.Kind == EventKind.CavernEntering).Time;
    double blocked = transitions.First(item => item.Kind == EventKind.CavernBlocked).Time;
    double escaped = transitions.Single(item => item.Kind == EventKind.FinalEscape).Time;
    Require(Equal(0, entering) && !Equal(entering + 0.04, blocked) &&
        Equal(blocked + 0.36, blocked + 0.40),
        "Cavern filtering must follow a successful passage and subsequent physical blockage.");
    Require(mixed.AsSpan(Sample(escaped + 0.151)).SequenceEqual(dry.AsSpan(Sample(escaped + 0.151))),
        "The finale changes the original audio after the 150 ms release.");
    Require(mixed.Length == dry.Length && mixed.All(float.IsFinite), "Invalid Cavern PCM.");

    var marks = new[] { new MusicalMark(52, 3, "refrain") };
    var options = new SearchOptions(1, 10000, Duration: 60, Variant: Variant.Cavern, Workers: 1, ReleaseAt: 52);
    var one = Search.Find(options, marks).Selected;
    var four = Search.Find(options with { Workers = 4 }, marks).Selected;
    Require(one.Length > 0 && one.Select(item => item.Seed).SequenceEqual(four.Select(item => item.Seed)),
        "Minute selection must preserve seed rankings across worker counts.");
    var full = Physics.Run(one[0].Spec);
    full.Validate();
    Require(Math.Abs(full.Events.Single(item => item.Kind == EventKind.FinalEscape).Time - 52) <= 0.12,
        "The minute trajectory missed its musical cue.");
}

static void Database()
{
    string root = Scratch();
    using var index = new LibraryIndex(Path.Combine(root, "état.sqlite"));
    index.Set("a'b", "rendering", null, "first");
    index.Set("a'b", "completed", "D:\\Mono vidéo.mp4", "second");
}

static void Format()
{
    Require(new VideoSettings().Frames(65) == 3900 && 65 * Music.SampleRate == 3120000, "Reference export contract changed.");
    bool invalid = false;
    try { new VideoSettings(1920, 1080).Frames(65); }
    catch (ArgumentException) { invalid = true; }
    Require(invalid, "Nonvertical format accepted.");
}

static void Corpus(int count)
{
    int cases = 0;
    int rareRejected = 0;
    for (int i = 0; i < count; i++)
    {
        int rings = i % 41 == 0 ? 5000 : 16 + i % 27;
        var variant = (Variant)(i % 7);
        var spec = Search.Generate(new(Rings: rings, Variant: variant), (ulong)(i + 1), []);
        try
        {
            var replay = Physics.Run(spec, (i & 63) == 0);
            if (replay.Motion.Length > 0 && rings < 100)
                VerifySamples(replay);
            cases++;
        }
        catch (PhysicsException error)
        {
            // The solver can reject unresolved grazing trajectories rather than commit unsafe segments.
            if (!error.Message.Contains("Continuous search exhausted", StringComparison.Ordinal)) throw;
            rareRejected++;
        }
    }
    Require(rareRejected <= count / 100, $"Too many numerical rejections ({rareRejected}/{count}).");
    Console.WriteLine($"  {cases} accepted physical runs · {rareRejected} conservatively rejected");
}

static async Task Media()
{
    string directory = Scratch();
    var tools = Toolchain.Locate();
    var progressFrames = new[] { 10, 1950, 3890 };
    var wave = new float[65 * Music.SampleRate * 2];
    foreach (int frame in progressFrames)
        for (int i = 0; i < 250; i++)
        {
            float value = (float)(0.65 * Math.Sin(i * 0.245) * Math.Sin(Math.PI * i / 250));
            int sample = (frame * 800 + i) * 2;
            wave[sample] = wave[sample + 1] = value;
        }
    string wav = Path.Combine(directory, "clock.wav"), mp4 = Path.Combine(directory, "clock.mp4");
    Music.WriteWav(wav, wave);
    string enable = string.Join("+", progressFrames.Select(frame => $"eq(n,{frame})"));
    await ExternalTool.RunAsync(tools.Ffmpeg, ["-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i",
        $"color=black:s=64x64:r=60:d=65,drawbox=c=white:t=fill:enable='{enable}'", "-i", wav,
        "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "256k", "-movflags", "+faststart", mp4]);
    var raw = Path.Combine(directory, "clock.rgba");
    var audio = Path.Combine(directory, "clock.f32");
    await ExternalTool.RunAsync(tools.Ffmpeg, ["-v", "error", "-y", "-i", mp4, "-map", "0:v", "-f", "rawvideo",
        "-pix_fmt", "gray", raw, "-map", "0:a", "-f", "f32le", audio]);
    var seen = File.ReadAllBytes(raw);
    Require(seen.Length == 3900 * 64 * 64, "Decoded video changed frame count.");
    var actual = Enumerable.Range(0, 3900).Where(i => seen[i * 64 * 64 + 500] > 128).ToArray();
    Require(progressFrames.SequenceEqual(actual), "Image flashes moved during muxing.");
    var bytes = File.ReadAllBytes(audio);
    foreach (int frame in progressFrames)
    {
        int center = frame * 800;
        int peak = Enumerable.Range(center - 1000, 2001)
            .MaxBy(i => Math.Abs(BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * 8, 4))));
        Require(Math.Abs(peak - center) <= 800, $"Audio drift beyond one frame at frame {frame}.");
    }
}

static string Scratch()
{
    string directory = Path.Combine("outputs", "qa", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    return Path.GetFullPath(directory);
}

static async Task Resume()
{
    var directory = Scratch();
    var spec = Setup(new Ring(0, 10, 2, 0, 0, 1)) with { Duration = 3 };
    var replay = Physics.Run(spec);
    string replayFile = Path.Combine(directory, "replay.json");
    StudioJson.Write(replayFile, replay);
    var input = new ProductionRequest(directory, new(Duration: 3), new(144, 256, 24), new(), new(), Replay: replayFile);
    var pipeline = new Production(Toolchain.Locate());
    using var cancel = new CancellationTokenSource();
    bool paused = false;
    try
    {
        await pipeline.RunAsync(input, new InlineProgress(item => { if (item.Stage == "rendu") cancel.Cancel(); }), cancel.Token);
    }
    catch (OperationCanceledException) { paused = true; }
    Require(paused && File.Exists(Path.Combine(directory, "sound-prison.replay.json")) &&
        !File.Exists(Path.Combine(directory, "sound-prison.mp4")), "Incorrect paused job state.");
    var recovered = await pipeline.RunAsync(input);
    Require(recovered.Length == 1 && recovered[0].Validation.Frames == 72, "Could not resume a saved job.");
    var started = File.GetLastWriteTimeUtc(recovered[0].Video);
    var repeated = await pipeline.RunAsync(input);
    Require(repeated.Length == 1 && started == File.GetLastWriteTimeUtc(repeated[0].Video), "Resume overwrote a valid export.");
}

sealed class InlineProgress(Action<JobProgress> changed) : IProgress<JobProgress>
{
    public void Report(JobProgress value) => changed(value);
}
