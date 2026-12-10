using System.Diagnostics;

namespace SoundPrison.Core;

public record SearchOptions(ulong Seed = 1, int Candidates = 500, int Rings = 24, double Duration = 65,
    Variant Variant = Variant.Chain, int Workers = 4, int Results = 3, bool StrictTiming = true,
    PhysicsSettings? Tuning = null, bool RequireFinal = true, double MaximumProgressGap = 11, int Layers = 5000,
    double? ReleaseAt = null);
public record PhysicsSettings(double BallRadius = 3.2, double Speed = 1, double Rotation = 1, double Opening = 1,
    double Spacing = 1, double Restitution = 0.995, double Friction = 0.004, double GravityX = 0, double GravityY = 0);
public record Score(double Music, double Progress, double Rewards, double Finale, double Path, double Variety, double Legibility)
{
    public double Total => 25 * Music + 20 * Progress + 15 * Rewards + 15 * Finale + 10 * Path + 10 * Variety + 5 * Legibility;
}
public record Candidate(ulong Seed, SimulationSpec Spec, Score Score, double First, double Final, int Events, double[] Signature);
public record SearchReport(Candidate[] Selected, int Accepted, Dictionary<string, int> Rejected, double Seconds);

public static class Search
{
    public static SimulationSpec Generate(SearchOptions options, ulong seed, MusicalMark[] music)
    {
        if (options.Rings is < 1 or > 10000)
            throw new ArgumentOutOfRangeException(nameof(options.Rings));
        var tuning = options.Tuning ?? new PhysicsSettings();
        if (tuning.BallRadius is < 1 or > 9 || tuning.Speed is < 0.25 or > 3 || tuning.Rotation is < 0 or > 3 ||
            tuning.Opening is < 0.4 or > 2 || tuning.Spacing is < 0.6 or > 3)
            throw new ArgumentException("Physics controls are outside the supported preset range.");
        if (options.Variant == Variant.Bands)
            return GenerateBands(options, seed, music, tuning);
        if (options.Variant == Variant.Cavern)
            return GenerateCavern(options, seed, music, tuning);
        if (options.Variant == Variant.Sol)
            return GenerateSol(options, seed, music, tuning);
        var random = new RandomStream(seed);
        double velocity = random.Between(160, 300) * tuning.Speed;
        double phase = random.Between(0, Math.Tau);
        double angular = random.Between(0.48, 1.55) * tuning.Rotation;
        double width = random.Between(0.85, 1.65) * tuning.Opening;
        double radius = Math.Max(36, tuning.BallRadius * 5.5);
        var rings = new Ring[options.Rings];
        for (int i = 0; i < rings.Length; i++)
        {
            var variant = options.Variant;
            bool mobile = variant == Variant.Mobile;
            bool resonant = variant == Variant.Resonance;
            var sign = variant is Variant.Alternating or Variant.Chain ? (i % 2 == 0 ? 1 : -1) :
                (random.Unit() < 0.5 ? -1 : 1);
            double thickness = variant == Variant.Resistance && i % 4 == 2 ? 3.8 : 2.4;
            double ringWidth = width * random.Between(0.8, 1.25) *
                (variant == Variant.Resistance && i % 4 == 2 ? 0.62 : 1);
            if (i == 0) ringWidth *= 0.62;
            double minimumWidth = 2 * Math.Asin(1.025 * tuning.BallRadius / (radius - thickness / 2));
            ringWidth = Math.Clamp(ringWidth, minimumWidth * (mobile ? 1.25 : 1), 2.59);
            double gapPhase = random.Between(0, Math.Tau);
            int chain = variant == Variant.Chain && (i == rings.Length / 3 || i == rings.Length * 2 / 3)
                && i > 0 && i < rings.Length - 4 ? 2 : 0;
            double beat = music.Length > 1 ? Math.Clamp(music[1].Time - music[0].Time, 0.18, 2.0) : 0.5;
            double rate = resonant ? Math.Tau / (beat * 4) : mobile ? 1.3 : 0;
            double wobble = mobile || resonant ? 0.12 : 0;
            double breathing = mobile ? ringWidth * 0.20 : 0;
            double angularBudget = velocity * 0.91 / (radius + thickness / 2);
            double extraRate = (wobble + breathing / 2) * rate;
            if (extraRate > angularBudget * 0.45)
            {
                double fraction = angularBudget * 0.45 / extraRate;
                wobble *= fraction;
                breathing *= fraction;
                extraRate *= fraction;
            }
            double spin = Math.Min(angular * random.Between(0.45, 1.2), angularBudget - extraRate);
            rings[i] = new(i, radius, thickness, gapPhase, sign * spin,
                ringWidth, variant == Variant.DoubleOpening && i % 3 != 1, breathing, wobble, rate, chain);
            radius += Math.Max(4.0 + tuning.BallRadius * 2.03, random.Between(11, 14) * tuning.Spacing);
        }
        return new SimulationSpec
        {
            Seed = seed, Rings = rings, Music = music, Duration = options.Duration, Variant = options.Variant, BallRadius = tuning.BallRadius,
            Position = Vec.Polar(random.Between(0, 12), phase + 1.3), Velocity = Vec.Polar(velocity, phase),
            MinimumSpeed = velocity * 0.82, MaximumSpeed = velocity * 1.5, Friction = tuning.Friction,
            Restitution = tuning.Restitution, Gravity = new(tuning.GravityX, tuning.GravityY)
        };
    }

    private static SimulationSpec GenerateSol(SearchOptions options, ulong seed, MusicalMark[] music, PhysicsSettings tuning)
    {
        var random = new RandomStream(seed);
        double ball = tuning.BallRadius * 0.25;
        double inner = 42;
        double thickness = 0.52;
        double startRadius = inner + thickness / 2;
        double pitch = thickness + Math.Max(2.08, 2.25 * tuning.Spacing) * ball;
        double speed = ball * random.Between(63, 83) * tuning.Speed;
        double phase = random.Between(-Math.PI, Math.PI);
        const double referenceSpin = 0.6360275408623545;
        double spin = referenceSpin * tuning.Rotation;
        var rings = new Ring[options.Rings];
        int group = 0;
        double drift = 0, arrival = 0;
        for (int i = 0; i < rings.Length; i++)
        {
            if (group == 0)
            {
                group = (int)random.Between(39, 55);
                phase += random.Between(1.55, 2.55) * (random.Unit() < 0.5 ? -1 : 1);
                drift = random.Between(0.004, 0.008) * (spin > 0 ? 1 : -1);
                arrival = (i + Math.Min(group, rings.Length - i) * 0.5) * options.Duration / rings.Length;
            }
            double radius = startRadius + i * pitch;
            double width = Math.Max(2 * Math.Asin(1.08 * ball / (inner * 0.67)),
                random.Between(0.42, 0.51) * tuning.Opening);
            double rate = spin * (1 + random.Between(-0.0012, 0.0012));
            double corner = inner / 0.42 * Math.Sqrt(1 + 256.0 / 81);
            double firstVisible = Math.Max(0, radius - thickness * 1.5 - corner);
            double forecast = firstVisible * options.Duration / (pitch * rings.Length);
            rings[i] = new(i, radius, thickness, phase + random.Between(-0.068, 0.068) +
                (spin - rate) * arrival + rate * forecast, rate, width);
            phase += drift;
            group--;
        }
        double launch = random.Between(-Math.PI, Math.PI);
        return new()
        {
            Seed = seed, Variant = Variant.Sol, BreakCavernRings = true, SolConstantSpeed = true,
            SolEnvelopeRadius = inner, Duration = options.Duration,
            Rings = rings, Music = music, BallRadius = ball,
            Position = Vec.Polar(inner * random.Between(0.45, 0.82), random.Between(-Math.PI, Math.PI)),
            Velocity = Vec.Polar(speed, launch), MinimumSpeed = speed * 0.95, MaximumSpeed = speed * 1.26,
            Gravity = new(tuning.GravityX, tuning.GravityY), Restitution = tuning.Restitution, Friction = tuning.Friction
        };
    }

    private static SimulationSpec GenerateCavern(SearchOptions options, ulong seed, MusicalMark[] music, PhysicsSettings tuning)
    {
        int count = options.Duration <= 15 ? 3 : 6;
        if (options.Duration < 6 || options.Layers < count || options.Layers > 105000 || tuning.Rotation <= 0)
            throw new ArgumentException("La caverne exige au moins 6 s, une rotation positive et des couches valides.");
        var rng = new RandomStream(seed);
        double ball = tuning.BallRadius;
        double radius = Math.Max(30, 7.5 * ball);
        double thickness = 3.2 * ball;
        double pitch = thickness + Math.Max(2.08, 2.6 * tuning.Spacing) * ball;
        double phase = rng.Between(-Math.PI, Math.PI);
        double direction = rng.Unit() < 0.5 ? -1 : 1;
        double drift = rng.Between(0.16, 0.30) * tuning.Rotation;
        double speed = rng.Between(9.6, 16.4) * ball * tuning.Speed;
        var rings = new Ring[count];
        for (int i = 0; i < count; i++)
        {
            double spin = Math.Min(drift * (i % 2 == 0 ? rng.Between(0.95, 1.6) : rng.Between(0.28, 0.69)),
                speed * 0.78 / (radius + thickness / 2));
            double wobbleRate = rng.Between(0.28, 0.64);
            double wobble = Math.Min(rng.Between(0.045, 0.115), spin * 0.38 / wobbleRate);
            double clear = 2 * Math.Asin(1.045 * ball / (radius - thickness / 2));
            double opening = Math.Clamp(rng.Between(0.98, 1.34) * tuning.Opening, clear, 1.65);
            double offset = i % 2 == 0 ? rng.Between(-0.2, 0.16) : rng.Between(0.65, 1.45);
            double angle = phase + direction * offset;
            if (count == 3 && i == 1)
            {
                var leading = rings[0];
                double headStart = Math.Max(0.025, Math.Abs(leading.AngularSpeed - direction * spin) * offset);
                angle = leading.Phase + direction * ((leading.GapWidth + opening) / 2 + headStart);
            }
            rings[i] = new(i, radius, thickness, angle, direction * spin, opening,
                Wobble: wobble, WobbleRate: wobbleRate);
            radius += pitch;
            phase += direction * rng.Between(-0.13, 0.23);
        }
        double bearing = rng.Between(-Math.PI, Math.PI);
        return new SimulationSpec
        {
            Seed = seed, Rings = rings, CavernLayers = options.Layers, BreakCavernRings = true, Music = music, Duration = options.Duration,
            Variant = Variant.Cavern, BallRadius = ball, Position = Vec.Polar(ball * 2.0, bearing - 0.61),
            Velocity = Vec.Polar(speed, bearing), MinimumSpeed = speed * 0.90, MaximumSpeed = speed * 1.55,
            Restitution = tuning.Restitution, Friction = tuning.Friction, Gravity = new(tuning.GravityX, tuning.GravityY)
        };
    }

    private static SimulationSpec GenerateBands(SearchOptions options, ulong seed, MusicalMark[] music, PhysicsSettings tuning)
    {
        int count = options.Duration <= 15 ? 3 : 6;
        if (options.Layers < count || options.Layers > 105000 || options.Duration < 6)
            throw new ArgumentException("La variante Prison à bandes exige au moins 6 s et un nombre de couches compatible.");
        var rng = new RandomStream(seed);
        double radius = Math.Max(29, tuning.BallRadius * 5 + 7);
        double thickness = tuning.BallRadius * 2.8;
        double pitch = thickness + Math.Max(tuning.BallRadius * 2.6,
            (count == 3 ? 36 : 44) * tuning.Speed * Math.Sqrt(tuning.Spacing));
        double angle = rng.Between(-Math.PI, Math.PI);
        double speed = rng.Between(31, 40) * tuning.Speed;
        double[] desired = count == 3 ? [2.4, 6.05, 10.1] : [4.1, 13.5, 24.0, 35.0, 46.0, 56.0];
        double scale = options.Duration / (count == 3 ? 12 : 65);
        var targets = new double[count];
        var layers = new int[count];
        var bands = new Ring[count];
        for (int i = 0; i < count; i++)
        {
            double target = desired[i] * scale;
            var mark = music.Where(m => m.Strength >= 2 && Math.Abs(m.Time - target) <= 0.65 * scale)
                .MinBy(m => Math.Abs(m.Time - target));
            targets[i] = Math.Clamp((mark?.Time ?? target) + rng.Between(-0.15, 0.10) * scale, 0.42, options.Duration - 0.4);
            layers[i] = options.Layers / count + (i < options.Layers % count ? 1 : 0);
            double opening = Math.Clamp(rng.Between(1.02, 1.31) * tuning.Opening, 0.63, 1.75);
            bands[i] = new(i, radius, thickness, rng.Between(-1, 1), 0, opening);
            radius += pitch;
        }
        return new SimulationSpec
        {
            Seed = seed, Rings = bands, Bands = new(layers, targets), Music = music, Duration = options.Duration,
            Variant = Variant.Bands, BallRadius = tuning.BallRadius, Position = Vec.Polar(tuning.BallRadius * 2.0, angle - 0.68),
            Velocity = Vec.Polar(speed, angle), MinimumSpeed = speed * 0.83, MaximumSpeed = speed * 1.65,
            Restitution = tuning.Restitution, Friction = tuning.Friction, Gravity = new(tuning.GravityX, tuning.GravityY)
        };
    }

    public static SearchReport Find(SearchOptions options, MusicalMark[] music, CancellationToken cancellation = default)
    {
        if (options.Candidates is < 1 or > 10000 || options.Variant == Variant.Bands && options.Candidates > 1000 ||
            options.Workers is < 1 or > 32 || options.Results < 1 ||
            !double.IsFinite(options.MaximumProgressGap) || options.MaximumProgressGap <= 0 ||
            options.ReleaseAt is { } release && (!double.IsFinite(release) || release <= 0 || release >= options.Duration))
            throw new ArgumentException("Candidate, worker or result count is outside its supported range.");
        var watch = Stopwatch.StartNew();
        var stream = new RandomStream(options.Seed);
        var seeds = Enumerable.Range(0, options.Candidates).Select(_ => stream.Next()).ToArray();
        var worked = new (Candidate? Candidate, string? Rejection)[seeds.Length];
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = options.Workers, CancellationToken = cancellation };
        int batch = options.Variant == Variant.Cavern ? 1000 : seeds.Length;
        for (int start = 0; start < seeds.Length; start += batch)
            Parallel.For(start, Math.Min(start + batch, seeds.Length), parallel, Evaluate);

        void Evaluate(int i)
        {
            var spec = Generate(options, seeds[i], music);
            try
            {
                var result = Physics.Run(spec, false, cancellation);
                worked[i] = options.Variant switch
                {
                    Variant.Cavern => RateCavern(result, options),
                    Variant.Sol => RateSol(result, options),
                    _ => Rate(result, options)
                };
                if (options.Variant == Variant.Cavern && options.StrictTiming &&
                    (worked[i].Rejection is "Progression ou évasion hors fenêtre" or "Évasion hors repère musical") &&
                    RetuneCavern(result, options) is { } retimed)
                    worked[i] = RateCavern(Physics.Run(retimed, false, cancellation), options);
                if (options.Variant is not (Variant.Bands or Variant.Cavern or Variant.Sol) && options.StrictTiming && worked[i].Candidate is null &&
                    Retune(result, options.MaximumProgressGap) is { } alternative)
                    worked[i] = Rate(Physics.Run(alternative, false, cancellation), options);
            }
            catch (PhysicsException error)
            {
                worked[i].Rejection = error.Message.Split(": ", 2)[1].Split(" at ring", 2)[0].Split(" near ring", 2)[0];
            }
        }
        var ranked = worked.Where(item => item.Candidate is not null).Select(item => item.Candidate!)
            .OrderByDescending(item => item.Score.Total).ThenBy(item => item.Seed).ToArray();
        var selected = new List<Candidate>();
        foreach (var item in ranked)
        {
            if (selected.Any(other => item.Signature.Zip(other.Signature)
                .Average(pair => Math.Abs(pair.First - pair.Second)) < 0.035))
                continue;
            selected.Add(item);
            if (selected.Count == options.Results)
                break;
        }
        var rejected = worked.Where(item => item.Rejection is not null).GroupBy(item => item.Rejection!)
            .OrderBy(group => group.Key).ToDictionary(group => group.Key, group => group.Count());
        return new(selected.ToArray(), ranked.Length, rejected, watch.Elapsed.TotalSeconds);
    }

    private static (Candidate?, string?) RateSol(Replay replay, SearchOptions options)
    {
        var passes = replay.Events.Where(e => e.Kind is EventKind.CavernPass or EventKind.FinalEscape).ToArray();
        var final = passes.LastOrDefault(e => e.Kind == EventKind.FinalEscape);
        if (passes.Length == 0 || final is null && (options.StrictTiming || options.RequireFinal))
            return (null, "Évasion Sol absente");

        var bursts = new List<int>();
        int count = 0, traps = 0;
        double previous = 0, biggestPause = 0;
        bool bounced = false;
        foreach (var cue in replay.Events)
        {
            if (cue.Kind == EventKind.Impact)
                bounced = true;
            if (cue.Kind is not (EventKind.CavernPass or EventKind.FinalEscape))
                continue;
            double pause = cue.Time - previous;
            if (count > 0 && (bounced || pause > 0.85))
            {
                bursts.Add(count);
                count = 0;
                if (bounced && pause >= 0.8)
                    traps++;
            }
            previous = cue.Time;
            biggestPause = Math.Max(biggestPause, pause);
            bounced = false;
            count++;
        }
        bursts.Add(count);

        int goodBursts = bursts.Count(n => n is >= 5 and <= 15);
        double target = options.Duration - 1;
        double end = final?.Time ?? options.Duration;
        double error = Math.Abs(end - target);
        bool longCut = options.Duration >= 45;
        if (options.StrictTiming && (goodBursts < (longCut ? 2 : 1) ||
            traps < (longCut ? 2 : 1) || biggestPause > options.Duration * 0.34 ||
            bursts.Max() > 15 || error > (longCut ? 0.8 : 2.0)))
            return (null, "Rafales, pièges ou évasion hors fenêtre");

        double[] signature = Enumerable.Range(1, 12)
            .Select(i => passes.Count(e => e.Time <= options.Duration * i / 12) / (double)replay.Spec.Rings.Length)
            .ToArray();
        var score = new Score(Math.Exp(-error * 3), Math.Exp(-biggestPause / (options.Duration * 0.4)),
            bursts.Where(n => n is >= 5 and <= 15).Sum() / (double)passes.Length,
            final is null ? 0 : Math.Exp(-error), 1 - passes[0].Time / options.Duration,
            Math.Min(1, traps / 3.0), bursts.Max() <= 15 ? 1 : 0);
        return (new(replay.Spec.Seed, replay.Spec, score, passes[0].Time, end, replay.Events.Length, signature), null);
    }

    public static bool MatchesCavernEdit(Replay replay, SearchOptions options) => RateCavern(replay, options).Item1 is not null;

    private static SimulationSpec? RetuneCavern(Replay replay, SearchOptions options)
    {
        var finale = Array.FindLast(replay.Events, item => item.Kind == EventKind.FinalEscape);
        if (finale is null)
            return null;
        double duration = replay.Spec.Duration;
        bool shortCut = duration <= 15;
        double center = duration * (shortCut ? 0.83 : 52.0 / 60);
        double window = shortCut ? 1.12 : duration / 60;
        double target = options.ReleaseAt ?? replay.Spec.Music
            .Where(mark => mark.Strength >= 2 && Math.Abs(mark.Time - center) <= window)
            .MinBy(mark => Math.Abs(mark.Time - finale.Time))?.Time ?? center;
        if (Math.Abs(target - center) > window)
            return null;
        double factor = finale.Time / target;
        double tolerance = replay.Spec.BreakCavernRings && !shortCut ? 0.17 : 0.12;
        return Math.Abs(factor - 1) <= tolerance ? ScaleTime(replay.Spec, factor) : null;
    }

    private static (Candidate?, string?) RateCavern(Replay replay, SearchOptions options)
    {
        var spec = replay.Spec;
        bool shortCut = spec.Duration <= 15;
        var passes = replay.Events.Where(item => item.Kind is EventKind.CavernPass or EventKind.FinalEscape).ToArray();
        int misses = replay.Events.Count(item => item.Kind == EventKind.CavernMiss);
        int blocks = replay.Events.Where(item => item.Kind == EventKind.CavernBlocked).Select(item => item.RingId).Distinct().Count();
        var finale = Array.FindLast(replay.Events, item => item.Kind == EventKind.FinalEscape);
        if (passes.Length == 0 || finale is null && (options.RequireFinal || options.StrictTiming))
            return (null, "Évasion durable absente");
        if (options.StrictTiming && (misses < (shortCut ? 2 : 3) || blocks < (shortCut ? 1 : 2)))
            return (null, "Tentatives manquées ou blocages insuffisants");
        double target = spec.Duration * (shortCut ? 0.83 : 52.0 / 60);
        double first = passes[0].Time, final = finale?.Time ?? spec.Duration;
        if (options.StrictTiming && (Math.Abs(final - target) > (shortCut ? 1.12 : spec.Duration / 60) ||
            shortCut && (first < 1.15 || first > 6.5)))
            return (null, "Progression ou évasion hors fenêtre");
        double sync = options.ReleaseAt is { } release ? Math.Abs(final - release) :
            spec.Music.Where(mark => mark.Strength >= 2).Select(mark => Math.Abs(mark.Time - final)).DefaultIfEmpty(0.12).Min();
        if (options.StrictTiming && !shortCut && sync > 0.12)
            return (null, "Évasion hors repère musical");

        var signature = new double[16];
        for (int i = 0; i < 12; i++)
        {
            double time = spec.Duration * (i + 1) / 12;
            signature[i] = passes.Count(item => item.Time <= time) / (double)passes.Length;
        }
        foreach (var item in passes)
            signature[12 + Math.Clamp((int)((item.Position.Angle + Math.PI) / Math.Tau * 4), 0, 3)] += 1.0 / passes.Length;
        var furthest = passes.GroupBy(item => item.RingId).Select(group => group.First().Time).ToArray();
        double largestPause = furthest.Zip(furthest.Skip(1), (a, b) => b - a).Prepend(first).Max();
        var score = new Score(Math.Exp(-sync / 0.17), Math.Exp(-largestPause / (spec.Duration * 0.42)),
            Math.Min(1, (misses + blocks) / 8.0), finale is null ? 0 : Math.Exp(-Math.Abs(final - target) / 2.5),
            1 - first / spec.Duration, Math.Min(1, blocks / 3.0), 1);
        return (new(spec.Seed, spec, score, first, final, replay.Events.Length, signature), null);
    }

    private static SimulationSpec? Retune(Replay replay, double maxProgressGap)
    {
        var spec = replay.Spec;
        var final = replay.Events.LastOrDefault(item => item.Kind == EventKind.FinalEscape);
        if (final is null)
            return null;
        double target = spec.Duration * (56.0 + (spec.Seed % 1000) * 0.0014) / 65.0;
        double factor = final.Time / target;
        if (factor is < 0.88 or > 1.12)
            return null;
        var crossings = replay.Events.Where(item => item.Kind == EventKind.Crossing).ToArray();
        double first = crossings[0].Time / factor * 65 / spec.Duration;
        if (first is < 2 or > 6 || crossings.Zip(crossings.Skip(1))
            .Any(pair => (pair.Second.Time - pair.First.Time) / factor > maxProgressGap * spec.Duration / 65))
            return null;
        return ScaleTime(spec, factor);
    }

    private static SimulationSpec ScaleTime(SimulationSpec spec, double factor) => spec with
    {
        Velocity = spec.Velocity * factor, MinimumSpeed = spec.MinimumSpeed * factor, MaximumSpeed = spec.MaximumSpeed * factor,
        Gravity = spec.Gravity * (factor * factor), Acceleration = spec.Acceleration * factor * factor, Drag = spec.Drag * factor,
        Rings = spec.Rings.Select(ring => ring with { AngularSpeed = ring.AngularSpeed * factor,
            WobbleRate = spec.Variant == Variant.Resonance ? ring.WobbleRate : ring.WobbleRate * factor }).ToArray()
    };

    private static (Candidate?, string?) Rate(Replay replay, SearchOptions options)
    {
        var spec = replay.Spec;
        var events = replay.Events;
        bool bands = spec.Variant == Variant.Bands;
        var successes = bands
            ? events.Where(item => item.Kind == EventKind.BandCleared)
                .Select(closed => events.Last(item => item.Kind == EventKind.BandExit && item.RingId == closed.RingId &&
                    item.Time <= closed.Time)).ToArray()
            : events.Where(item => item.Kind == EventKind.Crossing).ToArray();
        var finale = Array.FindLast(events, item => item.Kind == EventKind.FinalEscape);
        bool strict = options.StrictTiming;
        if (finale is null && (options.RequireFinal || strict))
            return (null, "No final escape");
        if (successes.Length == 0)
            return (null, "No confirmed crossing");
        double first = successes[0].Time;
        double final = finale?.Time ?? spec.Duration;
        double scale = spec.Duration / 65;
        if (bands)
        {
            int confirmations = events.Count(item => item.Kind == EventKind.BandCleared);
            if (confirmations != spec.Rings.Length - 1 || finale is null)
                return (null, "Cycle de bande incomplet");
            double minFirst = spec.Duration <= 15 ? spec.Duration * 0.10 : 3 * scale;
            double maxFirst = spec.Duration <= 15 ? spec.Duration * 0.32 : 6 * scale;
            if (first < minFirst || first > maxFirst)
                return (null, "Première libération hors fenêtre");
            if (final < 55 * scale || final > 59 * scale)
                return (null, "Libération finale hors fenêtre");
        }
        var intervals = successes.Zip(successes.Skip(1), (a, b) => b.Time - a.Time).Prepend(first).ToArray();
        double maxGap = intervals.Max();
        if (!bands && strict && (first < 2 * scale || first > 6 * scale))
            return (null, "First escape outside window");
        if (strict && (final < 55 * scale || final > 59 * scale))
            return (null, "Final escape outside window");
        if (strict && maxGap > (bands ? spec.Duration <= 15 ? 0.42 * spec.Duration : 15 * scale :
            options.MaximumProgressGap * scale))
            return (null, "Progress gap exceeds target");
        var specialIds = spec.Rings.Where(ring => ring.ChainCount > 0).Select(ring => ring.Id).ToHashSet();
        var prominent = successes.Where(item => specialIds.Contains(item.RingId))
            .Append(finale ?? successes[^1]).ToArray();
        double alignment(SimulationEvent item, int strength)
        {
            var marks = spec.Music.Where(mark => mark.Strength >= strength);
            return Math.Exp(-marks.Select(mark => Math.Abs(item.Time - mark.Time)).DefaultIfEmpty(0.12).Min() / 0.17);
        }
        var quadrants = events.Select(item => Math.Clamp((int)((item.Position.Angle + Math.PI) / Math.Tau * 12), 0, 11));
        double chainCount = events.Count(item => item.Kind == EventKind.Chain);
        var signature = new double[16];
        for (int i = 0; i < 12; i++)
        {
            double time = spec.Duration * (i + 1) / 12;
            signature[i] = successes.Count(item => item.Time <= time) / (double)successes.Length;
        }
        foreach (var item in successes)
            signature[12 + Math.Clamp((int)((item.Position.Angle + Math.PI) / Math.Tau * 4), 0, 3)] += 1.0 / successes.Length;
        var score = new Score(
            0.45 * successes.Average(item => alignment(item, 1)) + 0.55 * prominent.Average(item => alignment(item, 2)),
            Math.Exp(-Math.Max(0, maxGap / scale - 3.5) / 5),
            Math.Exp(-Math.Abs(first / scale - 4) / 3) * Math.Min(1, successes.Length / 10.0),
            finale is not null ? Math.Exp(-Math.Abs(final / scale - 56) / 5) : 0,
            quadrants.Distinct().Count() / 12.0,
            Math.Min(1, 0.5 + chainCount / 8 + events.Count(item => item.Kind == EventKind.Impact) / 300.0),
            Math.Min(1, 32.0 / spec.Rings.Length));
        return (new(spec.Seed, spec, score, first, final, events.Length, signature), null);
    }
}
