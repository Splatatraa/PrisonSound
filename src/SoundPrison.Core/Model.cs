using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundPrison.Core;

public readonly record struct Vec(double X, double Y)
{
    public static Vec Zero => default;
    [JsonIgnore] public double Length => Math.Sqrt(Dot(this, this));
    [JsonIgnore] public double Angle => Math.Atan2(Y, X);
    [JsonIgnore] public bool Finite => double.IsFinite(X) && double.IsFinite(Y);
    public static double Dot(Vec left, Vec right) => left.X * right.X + left.Y * right.Y;
    public static Vec Polar(double radius, double angle) => new(radius * Math.Cos(angle), radius * Math.Sin(angle));
    public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec operator *(Vec p, double scale) => new(p.X * scale, p.Y * scale);
    public static Vec operator /(Vec p, double scale) => p * (1 / scale);
}

public enum Variant { Classic, Alternating, Resistance, Chain, Resonance, Mobile, DoubleOpening, Bands, Cavern, Sol }
public enum EventKind
{
    Impact, Crossing, Chain, FinalEscape, GateOpening, GateClosing, GateClosed, BandExit, BandReturn, BandCleared,
    CavernPass, CavernReturn, CavernBlocked, CavernMiss, CavernEntering
}

public record GateSpan(int Tick, int Band, double Angle, double From, double To)
{
    public double Width(double time) => From + (To - From) * Math.Clamp(time * SimulationSpec.TickRate - Tick, 0, 1);
    [JsonIgnore] public double SideRate => (To - From) * SimulationSpec.TickRate / 2;
}

public record BandSettings(int[] Layers, double[] Targets);

public readonly record struct SolArrival(int Tick, double Contraction);

public record Ring(int Id, double Radius, double Thickness, double Phase, double AngularSpeed,
    double GapWidth, bool Double = false, double Breathing = 0, double Wobble = 0,
    double WobbleRate = 0, int ChainCount = 0)
{
    [JsonIgnore] public double Inner => Radius - Thickness / 2;
    [JsonIgnore] public double Outer => Radius + Thickness / 2;
    [JsonIgnore] public GateSpan? Gate { get; init; }
    [JsonIgnore] internal Ring? Mask { get; init; }
    public double Angle(double time) => Gate?.Angle ?? (Phase + AngularSpeed * time + Wobble * Math.Sin(WobbleRate * time));
    public double Width(double time) => Gate?.Width(time) ?? (GapWidth + Breathing * Math.Sin(WobbleRate * time));
    public double SideRate(double time, int side) => Gate is { } sweep ? side * sweep.SideRate : AngularSpeed +
        (Wobble + side * Breathing / 2) * WobbleRate * Math.Cos(WobbleRate * time);
    private double EdgeRate => Gate is { } sweep ? Math.Abs(sweep.SideRate) :
        Math.Abs(AngularSpeed) + (Math.Abs(Wobble) + Math.Abs(Breathing) / 2) * Math.Abs(WobbleRate);
    [JsonIgnore] public double MaxEdgeSpeed => Outer * Math.Max(EdgeRate, Mask?.EdgeRate ?? 0);

    public (double Center, double Width, double LeftRate, double RightRate) Aperture(double time)
    {
        double center = Angle(time), width = Width(time);
        if (Mask is not { } other)
            return (center, width, SideRate(time, -1), SideRate(time, 1));
        double offset = Geometry.Wrapped(other.Angle(time) - center);
        double otherHalf = other.Width(time) / 2;
        double left = Math.Max(-width / 2, offset - otherHalf);
        double right = Math.Min(width / 2, offset + otherHalf);
        return (center + (left + right) / 2, Math.Max(0, right - left),
            left > -width / 2 ? other.SideRate(time, -1) : SideRate(time, -1),
            right < width / 2 ? other.SideRate(time, 1) : SideRate(time, 1));
    }
}

public record MusicalMark(double Time, int Strength = 1, string Label = "beat");

public record SimulationSpec
{
    public const int TickRate = 240;
    public ulong Seed { get; init; }
    public double Duration { get; init; } = 65;
    public double BallRadius { get; init; } = 3.2;
    public Vec Position { get; init; }
    public Vec Velocity { get; init; }
    public Vec Gravity { get; init; }
    public double Restitution { get; init; } = 0.995;
    public double Friction { get; init; } = 0.01;
    public double Drag { get; init; }
    public double MinimumSpeed { get; init; } = 60;
    public double Acceleration { get; init; } = 14;
    public double MaximumSpeed { get; init; } = 380;
    public Variant Variant { get; init; }
    public Ring[] Rings { get; init; } = [];
    public MusicalMark[] Music { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BandSettings? Bands { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? CavernLayers { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BreakCavernRings { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SolConstantSpeed { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SolEnvelopeRadius { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SolArrival[]? SolArrivals { get; init; }
    [JsonIgnore] internal bool SolTightEnvelope => SolEnvelopeRadius == Rings[0].Inner;
    [JsonIgnore] public int? DisplayLayers => CavernLayers ?? Bands?.Layers.Sum();

    public Ring CavernWall(int depth) => BreakCavernRings && depth + 1 < Rings.Length
        ? Rings[depth] with { Mask = Rings[depth + 1] } : Rings[depth];

    public void Validate()
    {
        if (!Position.Finite || !Velocity.Finite || !Gravity.Finite ||
            !new[] { Duration, BallRadius, Restitution, Friction, Drag, MinimumSpeed, Acceleration, MaximumSpeed }.All(double.IsFinite) ||
            Duration is <= 0 or > 600 || BallRadius <= 0 || Restitution is < 0 or > 1 || Friction is < 0 or > 1 ||
            Drag < 0 || MinimumSpeed < 0 || Acceleration is < 0 or > 1e7 || Gravity.Length > 1e7 ||
            MaximumSpeed is <= 0 or > 1e7 || MinimumSpeed > MaximumSpeed ||
            Velocity.Length > MaximumSpeed || Rings.Length is < 1 or > 10000)
            throw new ArgumentException("Invalid simulation dimensions, forces or initial state.");

        var previousOuter = 0.0;
        var ids = new HashSet<int>();
        foreach (var ring in Rings)
        {
            double leastWidth = ring.GapWidth - Math.Abs(ring.Breathing);
            double mostWidth = ring.GapWidth + Math.Abs(ring.Breathing);
            if (!new[] { ring.Radius, ring.Thickness, ring.Phase, ring.AngularSpeed, ring.GapWidth,
                    ring.Breathing, ring.Wobble, ring.WobbleRate, ring.MaxEdgeSpeed }.All(double.IsFinite) ||
                !ids.Add(ring.Id) || ring.Inner <= BallRadius || ring.Outer > 1_000_000 ||
                ring.Thickness <= 0 || (previousOuter > 0 && ring.Inner - previousOuter <= 2.01 * BallRadius) ||
                leastWidth <= 0 || mostWidth >= (ring.Double ? Math.PI : Math.Tau) ||
                ring.Inner * Math.Sin(Math.Min(leastWidth, Math.PI) / 2) < BallRadius * 1.015 ||
                ring.ChainCount is < 0 or > 3)
                throw new ArgumentException($"Ring {ring.Id} has invalid geometry or no safe passage.");
            previousOuter = ring.Outer;
        }
        if (Position.Length + BallRadius >= Rings[0].Inner)
            throw new ArgumentException("The ball must start entirely inside the first ring.");
        if (Variant == Variant.Bands)
        {
            if (Bands is not { } bands || Rings.Length > 8 || bands.Layers.Length != Rings.Length || bands.Targets.Length != Rings.Length ||
                bands.Layers.Any(count => count is < 1 or > 105000) || bands.Layers.Sum(count => (long)count) > 105000 ||
                bands.Targets.Any(t => !double.IsFinite(t) || t < 0.25 || t >= Duration) ||
                bands.Targets.Zip(bands.Targets.Skip(1)).Any(pair => pair.First >= pair.Second) ||
                Rings.Where((ring, i) => ring.Id != i || ring.Double || ring.AngularSpeed != 0 ||
                    ring.Breathing != 0 || ring.Wobble != 0 || ring.ChainCount != 0).Any())
                throw new ArgumentException("Invalid bands, layer counts or gate schedule.");
        }
        else if (Bands is not null)
            throw new ArgumentException("Band settings require the Bands variant.");
        if (Variant == Variant.Cavern ? CavernLayers is null || CavernLayers < Rings.Length || CavernLayers > 105000 ||
            Rings.Length > 8 || Rings.Where((ring, i) => ring.Id != i || ring.Double || ring.Breathing != 0 ||
                Math.Abs(ring.AngularSpeed) <= Math.Abs(ring.Wobble * ring.WobbleRate) || ring.ChainCount != 0 ||
                BreakCavernRings && ring.GapWidth >= Math.PI).Any()
            : CavernLayers is not null || BreakCavernRings && Variant != Variant.Sol)
            throw new ArgumentException("Invalid continuous cavern geometry or layer count.");
        if (SolConstantSpeed && (Variant != Variant.Sol || Velocity.Length <= 0))
            throw new ArgumentException("La vitesse constante est réservée à Sol avec une vitesse initiale positive.");
        if (SolArrivals is { } arrivals &&
            (Variant != Variant.Sol || !SolTightEnvelope || !SolConstantSpeed || arrivals.Length < 2 ||
             arrivals[0] != new SolArrival(0, 0) ||
             arrivals.Any(cue => !double.IsFinite(cue.Contraction) || cue.Tick < 0 || cue.Tick > Duration * TickRate) ||
             arrivals[^1].Contraction >= Rings[^1].Inner - BallRadius ||
             arrivals.Zip(arrivals.Skip(1)).Any(pair => pair.Second.Tick <= pair.First.Tick ||
                 pair.Second.Contraction < pair.First.Contraction ||
                 (pair.Second.Contraction - pair.First.Contraction) * TickRate >
                     2 * Velocity.Length * (pair.Second.Tick - pair.First.Tick))))
            throw new ArgumentException("Invalid Sol arrival schedule.");
        if (SolEnvelopeRadius is { } envelope &&
            (!SolConstantSpeed || !double.IsFinite(envelope) ||
             (!SolTightEnvelope && envelope <= Rings[0].Outer + 2 * BallRadius) ||
             envelope > Rings[0].Inner / 0.42 ||
             Rings.Any(ring => SolTightEnvelope && ring.Wobble != 0 ||
                 ring.GapWidth < 2 * Math.Asin(1.06 * BallRadius / Physics.SolMinimumInner(this)))))
            throw new ArgumentException("L’enveloppe Sol doit tenir dans le cadre et laisser passer la bille.");
        if (Variant == Variant.Sol && (!BreakCavernRings || Rings.Where((ring, i) =>
            ring.Id != i || ring.Double || ring.Breathing != 0 || ring.ChainCount != 0 ||
            ring.GapWidth >= Math.PI).Any()))
            throw new ArgumentException("Sol nécessite des anneaux individuels et ordonnés.");
        if (Music.Any(mark => !double.IsFinite(mark.Time) || mark.Time < 0 || mark.Strength < 1) ||
            Music.Zip(Music.Skip(1)).Any(pair => pair.First.Time > pair.Second.Time))
            throw new ArgumentException("Music marks must be finite and sorted.");
    }
}

public record SimulationEvent(int Tick, double Subtick, EventKind Kind, int RingId, int? CauseId, Vec Position,
    Vec Normal, double Intensity, int Remaining)
{
    [JsonIgnore] public double Time => (Tick + Subtick) / SimulationSpec.TickRate;
}

public record Motion(double Start, Vec Position, Vec Velocity);
public record RadialMove(int Tick, double From, double To);

public record Replay(int Version, SimulationSpec Spec, Motion[] Motion, SimulationEvent[] Events,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] GateSpan[]? Gates = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RadialMove[]? RadialMoves = null)
{
    public const int BandVersion = 2;
    public const int ContinuousCavernVersion = 3;
    public const int CurrentVersion = 4;
    public const int SolVersion = 5;

    public double ContractionAt(double time)
    {
        if (RadialMoves is not { Length: > 0 } moves)
            return 0;
        double tick = time * SimulationSpec.TickRate;
        int low = 0, high = moves.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (moves[middle].Tick <= tick)
                low = middle + 1;
            else
                high = middle;
        }
        if (low == 0) return 0;
        var move = moves[low - 1];
        double progress = Math.Clamp(tick - move.Tick, 0, 1);
        double fraction = Spec.SolEnvelopeRadius is null ? progress * progress * (3 - 2 * progress) : progress;
        return move.From + (move.To - move.From) * fraction;
    }

    public Ring SolWall(int index, double time)
    {
        var ring = Spec.Rings[index];
        if (Spec.SolTightEnvelope)
        {
            double threshold = Physics.SolSpinOffset(Spec, ring);
            if (threshold > 0)
            {
                var moves = RadialMoves!;
                int low = 0, high = moves.Length;
                while (low < high)
                {
                    int mid = (low + high) / 2;
                    if (moves[mid].To < threshold) low = mid + 1;
                    else high = mid;
                }

                double delay = time;
                if (low < moves.Length)
                {
                    var move = moves[low];
                    double start = (move.Tick + (threshold - move.From) / (move.To - move.From)) / SimulationSpec.TickRate;
                    delay = Math.Min(time, start);
                }
                ring = ring with { Phase = ring.Phase - delay * ring.AngularSpeed };
            }
        }
        return Physics.SolWall(ring, Spec.BallRadius, ContractionAt(time));
    }
    public string Hash() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this, StudioJson.Options)));

    public void Validate()
    {
        Spec.Validate();
        int expectedVersion = Spec.Variant == Variant.Sol ? SolVersion : Spec.Variant == Variant.Cavern
            ? Spec.BreakCavernRings ? CurrentVersion : ContinuousCavernVersion
            : Spec.Bands is null ? 1 : BandVersion;
        if ((RadialMoves is not null) != (Spec.Variant == Variant.Sol) ||
            Version != expectedVersion || Motion.Length == 0 || Motion[0].Start != 0 ||
            (Motion[0].Position - Spec.Position).Length > 1e-8)
            throw new InvalidDataException("Rejeu absent, incomplet ou incompatible.");
        Motion? before = null;
        foreach (var segment in Motion)
        {
            if (!double.IsFinite(segment.Start) || segment.Start < 0 || segment.Start > Spec.Duration ||
                !segment.Position.Finite || !segment.Velocity.Finite || segment.Velocity.Length > Spec.MaximumSpeed * 1.0000001)
                throw new InvalidDataException("Rejeu hors limites.");
            if (Spec.SolConstantSpeed && Math.Abs(segment.Velocity.Length - Spec.Velocity.Length) > 1e-7)
                throw new InvalidDataException("La vitesse de Sol doit rester constante.");
            if (before is { } previous)
            {
                var elapsed = segment.Start - previous.Start;
                if (elapsed < 0 || elapsed > 1.000001 / SimulationSpec.TickRate ||
                    (previous.Position + previous.Velocity * elapsed - segment.Position).Length > 1e-6)
                    throw new InvalidDataException("Discontinuité de trajectoire dans le rejeu.");
            }
            before = segment;
        }
        if (Spec.Duration - before!.Start > 1.000001 / SimulationSpec.TickRate)
            throw new InvalidDataException("Le rejeu s’arrête avant la durée demandée.");
        if (Spec.Bands is { } bands)
        {
            ValidateBands(bands);
            return;
        }
        if (Spec.SolEnvelopeRadius is not null)
        {
            var expected = Physics.Run(Spec);
            if (!Motion.SequenceEqual(expected.Motion) || !Events.SequenceEqual(expected.Events) ||
                !RadialMoves!.SequenceEqual(expected.RadialMoves!))
                throw new InvalidDataException("Le rejeu Sol ne correspond pas aux passages physiques et à l’enveloppe.");
            return;
        }
        if (Spec.Variant is Variant.Cavern or Variant.Sol)
        {
            ValidateCavern();
            return;
        }
        var active = Spec.Rings.Select(ring => ring.Id).ToHashSet();
        var removed = new HashSet<int>();
        double last = 0;
        bool final = false;
        foreach (var item in Events)
        {
            if (!double.IsFinite(item.Time) || item.Time < last || item.Time > Spec.Duration + 1e-10 ||
                item.Subtick is < 0 or > 1.00000001 || !item.Position.Finite || !item.Normal.Finite ||
                !double.IsFinite(item.Intensity) || (At(Math.Min(item.Time, Spec.Duration)).Position - item.Position).Length > 1e-6 ||
                item.Kind is not (EventKind.Impact or EventKind.Crossing or EventKind.Chain or EventKind.FinalEscape))
                throw new InvalidDataException("Événement de rejeu hors limites.");
            if (item.Kind is EventKind.Crossing or EventKind.Chain)
            {
                if (!active.Remove(item.RingId) ||
                    item.Kind == EventKind.Chain && (item.CauseId is not { } cause || !removed.Contains(cause)))
                    throw new InvalidDataException("Retrait d’anneau incohérent dans le rejeu.");
                removed.Add(item.RingId);
            }
            if (item.Kind == EventKind.FinalEscape)
            {
                if (active.Count > 0 || final || item.RingId != Spec.Rings[^1].Id || !removed.Contains(item.RingId))
                    throw new InvalidDataException("Évasion finale incohérente dans le rejeu.");
                final = true;
            }
            if (item.Remaining != active.Count)
                throw new InvalidDataException("Compteur incohérent dans le rejeu.");
            last = item.Time;
        }
    }

    private void ValidateCavern()
    {
        int depth = 0;
        double last = 0;
        bool exposed = false, entering = false, final = false;
        if (Gates is not null)
            throw new InvalidDataException("La caverne dérive ses ouvertures de la géométrie des anneaux.");
        if (RadialMoves is { } moves)
        {
            int previousTick = -1, passed = 0, cursor = 0, motionCursor = 0;
            double offset = 0;
            foreach (var move in moves)
            {
                double start = move.Tick / (double)SimulationSpec.TickRate;
                double end = (move.Tick + 1.0) / SimulationSpec.TickRate;
                while (cursor < Events.Length && Events[cursor].Time <= start)
                {
                    if (Events[cursor].Kind is EventKind.CavernPass or EventKind.FinalEscape)
                        passed++;
                    cursor++;
                }

                if (passed == 0 || passed >= Spec.Rings.Length ||
                    move.Tick <= previousTick || end > Spec.Duration + 1e-10 ||
                    move.From != offset || !double.IsFinite(move.To) || move.To <= move.From ||
                    move.To - move.From > Physics.SolStepLimit(Spec) + 1e-9 ||
                    move.To > Physics.SolTarget(Spec, passed) + 1e-9)
                    throw new InvalidDataException("Resserrement Sol hors limites.");

                double reach = Math.Max(At(start).Position.Length, At(end).Position.Length);
                while (motionCursor < Motion.Length && Motion[motionCursor].Start < end)
                {
                    var segment = Motion[motionCursor++];
                    if (segment.Start >= start)
                        reach = Math.Max(reach, segment.Position.Length);
                }
                if (reach + Spec.BallRadius >= Spec.Rings[passed].Inner - move.To)
                    throw new InvalidDataException("Une paroi Sol en mouvement recouvre la bille.");
                previousTick = move.Tick;
                offset = move.To;
            }
        }
        foreach (var item in Events)
        {
            if (!double.IsFinite(item.Time) || item.Time < last || item.Time > Spec.Duration + 1e-10 ||
                item.Subtick is < 0 or > 1.00000001 || !item.Position.Finite || !item.Normal.Finite ||
                !double.IsFinite(item.Intensity) || (At(Math.Min(item.Time, Spec.Duration)).Position - item.Position).Length > 1e-6 ||
                item.RingId < 0 || item.RingId >= Spec.Rings.Length)
                throw new InvalidDataException("Événement de caverne hors limites.");
            var ring = RadialMoves is null ? Spec.Rings[item.RingId] : SolWall(item.RingId, item.Time);
            switch (item.Kind)
            {
                case EventKind.CavernEntering when !final && !entering && item.RingId == depth &&
                    Math.Abs(item.Position.Length - ring.Inner + Spec.BallRadius) < 0.003:
                    entering = true;
                    break;
                case EventKind.CavernPass or EventKind.FinalEscape when !final && entering && item.RingId == depth &&
                    Math.Abs(item.Position.Length - ring.Outer - Spec.BallRadius) < 0.003:
                    depth++;
                    exposed = true;
                    entering = false;
                    if (item.Kind == EventKind.FinalEscape)
                    {
                        if (depth != Spec.Rings.Length)
                            throw new InvalidDataException("L’évasion doit franchir le dernier anneau.");
                        final = true;
                    }
                    break;
                case EventKind.CavernReturn when !Spec.BreakCavernRings && !final && !entering && item.RingId == depth - 1 &&
                    Math.Abs(item.Position.Length - ring.Inner + Spec.BallRadius) < 0.003:
                    depth--;
                    exposed = false;
                    break;
                case EventKind.CavernBlocked when !final && exposed && item.RingId == depth:
                    exposed = false;
                    break;
                case EventKind.CavernMiss when !final && !entering && item.RingId == depth &&
                    Math.Abs(item.Position.Length - ring.Inner + Spec.BallRadius) < 0.003:
                case EventKind.Impact when !Spec.BreakCavernRings || !final && item.RingId == depth:
                    break;
                default:
                    throw new InvalidDataException("Transition de caverne incohérente.");
            }
            if (item.Remaining != Spec.Rings.Length - depth)
                throw new InvalidDataException("Profondeur de caverne incohérente.");
            last = item.Time;
        }
        if (entering || Spec.BreakCavernRings && depth == Spec.Rings.Length && !final)
            throw new InvalidDataException("Le passage annoncé n’a pas été franchi.");
        if (final && !Spec.BreakCavernRings)
        {
            double radius = Spec.Rings[^1].Outer + Spec.BallRadius;
            double released = Events.Single(item => item.Kind == EventKind.FinalEscape).Time;
            for (int i = 0; i < Motion.Length; i++)
            {
                var span = Motion[i];
                double end = i + 1 < Motion.Length ? Motion[i + 1].Start : Spec.Duration;
                if (end < released) continue;
                double speedSquared = Vec.Dot(span.Velocity, span.Velocity);
                double closest = speedSquared > 0 ? -Vec.Dot(span.Position, span.Velocity) / speedSquared : 0;
                closest = Math.Clamp(closest, Math.Max(span.Start, released) - span.Start, end - span.Start);
                if ((span.Position + span.Velocity * closest).Length < radius - 1e-6)
                    throw new InvalidDataException("La bille revient vers le dernier anneau après l’évasion.");
            }
        }
    }

    private void ValidateBands(BandSettings bands)
    {
        int remaining = bands.Layers.Sum(), band = 0, lastTick = -1;
        double last = 0;
        bool outside = false, final = false;
        foreach (var gate in Gates ?? throw new InvalidDataException("Courbes de portes manquantes."))
        {
            if (gate.Tick <= lastTick || gate.Tick >= Math.Ceiling(Spec.Duration * SimulationSpec.TickRate) ||
                gate.Band < 0 || gate.Band >= bands.Layers.Length || !double.IsFinite(gate.Angle) ||
                !double.IsFinite(gate.From) || !double.IsFinite(gate.To) || Math.Min(gate.From, gate.To) < 0 ||
                Math.Max(gate.From, gate.To) > Spec.Rings[gate.Band].GapWidth + 1e-10)
                throw new InvalidDataException("Courbe de porte invalide.");
            lastTick = gate.Tick;
        }
        foreach (var item in Events)
        {
            if (!Enum.IsDefined(item.Kind) || !double.IsFinite(item.Time) || item.Time < last ||
                item.Time > Spec.Duration + 1e-10 || item.Subtick is < 0 or > 1.00000001 ||
                item.RingId < 0 || item.RingId >= bands.Layers.Length || !item.Position.Finite ||
                !item.Normal.Finite || !double.IsFinite(item.Intensity) ||
                (At(Math.Min(item.Time, Spec.Duration)).Position - item.Position).Length > 1e-6)
                throw new InvalidDataException("Événement de bande invalide.");
            if (item.Kind is not EventKind.Impact && (final || item.RingId != band))
                throw new InvalidDataException("Ordre des bandes incohérent.");
            switch (item.Kind)
            {
                case EventKind.BandExit when !outside && band < bands.Layers.Length - 1:
                    outside = true;
                    break;
                case EventKind.BandReturn when outside:
                    outside = false;
                    break;
                case EventKind.BandCleared when outside:
                    outside = false;
                    remaining -= bands.Layers[band++];
                    break;
                case EventKind.FinalEscape when band == bands.Layers.Length - 1:
                    remaining -= bands.Layers[band];
                    final = true;
                    break;
                case EventKind.Impact or EventKind.GateOpening or EventKind.GateClosing or EventKind.GateClosed:
                    break;
                default:
                    throw new InvalidDataException("Transition de bande incohérente.");
            }
            if (item.Remaining != remaining)
                throw new InvalidDataException("Compteur de couches incohérent.");
            last = item.Time;
        }
    }

    public GateSpan? GateAt(double time)
    {
        if (Gates is not { } track)
            return null;
        int tick = Math.Min((int)Math.Floor(time * SimulationSpec.TickRate + 1e-9),
            (int)Math.Ceiling(Spec.Duration * SimulationSpec.TickRate) - 1);
        int low = 0, high = track.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (track[middle].Tick < tick) low = middle + 1;
            else high = middle;
        }
        return low < track.Length && track[low].Tick == tick ? track[low] : null;
    }

    public Motion At(double time)
    {
        int low = 0, high = Motion.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (Motion[middle].Start <= time)
                low = middle + 1;
            else
                high = middle;
        }
        var segment = Motion[Math.Max(0, low - 1)];
        return segment with { Position = segment.Position + segment.Velocity * (time - segment.Start) };
    }
}

public static class StudioJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
        ?? throw new InvalidDataException($"Empty JSON document: {path}");

    public static void Write<T>(string path, T data)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        string temporary = path + ".partial";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(data, Options));
        File.Move(temporary, path, true);
    }
}

public struct RandomStream(ulong state)
{
    public ulong Next()
    {
        ulong x = unchecked(state += 0x9E3779B97F4A7C15UL);
        x = unchecked((x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL);
        x = unchecked((x ^ (x >> 27)) * 0x94D049BB133111EBUL);
        return x ^ (x >> 31);
    }

    public double Unit() => (Next() >> 11) * (1.0 / (1UL << 53));
    public double Between(double min, double max) => min + (max - min) * Unit();
}
