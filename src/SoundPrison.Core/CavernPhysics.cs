namespace SoundPrison.Core;

public static partial class Physics
{
    private static Replay RunCavern(SimulationSpec spec, bool captureMotion, CancellationToken cancellation)
    {
        var rings = spec.Rings;
        bool breaks = spec.BreakCavernRings;
        bool sol = spec.Variant == Variant.Sol;
        double? envelope = spec.SolEnvelopeRadius;
        var walls = spec.SolTightEnvelope ? (Ring[])rings.Clone() :
            breaks && !sol ? rings.Select((_, index) => spec.CavernWall(index)).ToArray() : rings;
        int spinning = 0, cueIndex = 1;
        List<RadialMove>? moves = sol && captureMotion ? [] : null;
        double contraction = 0;
        double stepLimit = sol ? SolStepLimit(spec) : 0;
        int ticks = (int)Math.Ceiling(spec.Duration * SimulationSpec.TickRate);
        var motion = new List<Motion>(captureMotion ? ticks + 128 : 0);
        var events = new List<SimulationEvent>();
        var position = spec.Position;
        var velocity = spec.Velocity;
        double skin = spec.BallRadius * 0.00015;
        int depth = 0, exteriorExit = -1;
        bool atEdge = false, exposed = false;
        SimulationEvent? entering = null;
        int enteringIndex = 0;
        for (int tick = 0; tick < ticks; tick++)
        {
            if ((tick & 127) == 0) cancellation.ThrowIfCancellationRequested();
            double begin = tick * Step;
            double horizon = Math.Min(Step, spec.Duration - begin);
            if (spec.SolConstantSpeed)
            {
                var steered = velocity + spec.Gravity * horizon;
                if (steered.Length > 0)
                    velocity = steered * (spec.Velocity.Length / steered.Length);
            }
            else
                velocity = Integrate(spec, velocity, horizon);
            Ring? active = sol && depth < rings.Length ? SolWall(rings[depth], spec.BallRadius, contraction) : null;
            double inward = 0, nextContraction = contraction;
            if (spec.SolArrivals is { } arrivals && active is not null && horizon >= Step - 1e-10)
            {
                while (cueIndex < arrivals.Length && arrivals[cueIndex].Tick < tick + 1)
                    cueIndex++;
                if (cueIndex < arrivals.Length)
                {
                    var from = arrivals[cueIndex - 1];
                    var to = arrivals[cueIndex];
                    double progress = (double)(tick + 1 - from.Tick) / (to.Tick - from.Tick);
                    nextContraction = from.Contraction + (to.Contraction - from.Contraction) * progress;
                    inward = (nextContraction - contraction) / Step;
                    if (nextContraction > contraction)
                        moves?.Add(new(tick, contraction, nextContraction));
                }
            }
            else if (spec.SolArrivals is null && envelope is not null && active is not null &&
                (depth > 0 || spec.SolTightEnvelope) && horizon >= Step - 1e-10)
            {
                double delta = Math.Min(SolTarget(spec, depth) - contraction, stepLimit);
                if (delta > 1e-10)
                {
                    inward = delta / Step;
                    nextContraction += delta;
                    moves?.Add(new(tick, contraction, nextContraction));
                }
            }
            else if (envelope is null && active is { } current && depth > 0 && horizon >= Step - 1e-10)
            {
                // The ball's entire swept disk stays inside the new inner radius, even during a grazing approach.
                double reach = Math.Max(position.Length, (position + velocity * horizon).Length) + spec.BallRadius + 2 * skin;
                double room = current.Inner - reach;
                double delta = Math.Min(SolTarget(spec, depth) - contraction,
                    Math.Min(room / 2, stepLimit * Math.Clamp(room / (1.25 * spec.BallRadius), 0, 1)));
                if (delta > 1e-10)
                {
                    moves?.Add(new(tick, contraction, contraction + delta));
                    contraction += delta;
                    if (captureMotion) motion.Add(new(begin, position, velocity));
                    position += velocity * horizon;
                    continue;
                }
            }
            if (spec.SolTightEnvelope)
            {
                // A circle beyond the viewport corners is entirely out of frame.
                while (spinning < walls.Length && SolSpinOffset(spec, rings[spinning]) <= nextContraction)
                {
                    var ring = rings[spinning];
                    double threshold = SolSpinOffset(spec, ring);
                    double start = threshold <= 0 ? 0 : threshold <= contraction
                        ? begin : begin + (threshold - contraction) / inward;
                    walls[spinning++] = ring with { Phase = ring.Phase - start * ring.AngularSpeed };
                }
            }
            double elapsed = 0;
            for (int iteration = 0; elapsed < horizon; iteration++)
            {
                if (iteration == ContactBudget)
                    throw new PhysicsException(spec.Seed, tick, "Cavern contact budget exhausted.");
                if (captureMotion) motion.Add(new(begin + elapsed, position, velocity));
                double limit = horizon - elapsed;
                double offset = contraction + inward * elapsed;
                var (first, last) = sol
                    ? (depth, Math.Min(rings.Length, depth + 1))
                    : Candidates(rings, position, velocity, limit, spec.BallRadius + skin);
                if (breaks)
                {
                    first = Math.Max(first, depth);
                    last = Math.Min(last, depth + 1);
                }
                Hit? hit = null;
                if (spec.SolArrivals is not null && first < last && rings[first].Inner - offset - inward * limit <= spec.BallRadius)
                    throw new PhysicsException(spec.Seed, tick, "Sol arrival collapses an active ring.");
                for (int i = first; i < last; i++)
                {
                    var wall = sol ? SolWall(walls[i], spec.BallRadius, offset) : walls[i];
                    if (sol && Math.Max(position.Length, (position + velocity * limit).Length) +
                        spec.BallRadius + skin < wall.Inner - inward * limit)
                        continue;
                    var contact = FirstContact(spec, tick, i, position, velocity, begin + elapsed, hit?.Time ?? limit,
                        skin, wall, -inward);
                    if (contact is { } next && (hit is null || next.Time < hit.Value.Time))
                        hit = next;
                }

                double advance = hit?.Time ?? limit;
                EventKind? transition = null;
                int ringId = depth;
                if (depth < rings.Length)
                {
                    var ring = sol ? SolWall(rings[depth], spec.BallRadius, offset) : rings[depth];
                    if (ExitTime(position, velocity, ring.Outer + spec.BallRadius + skin, advance, -inward) is { } exit &&
                        (hit is null || exit < advance))
                    {
                        advance = exit;
                        transition = EventKind.CavernPass;
                    }
                    double mouth = ring.Inner - spec.BallRadius - skin;
                    if (entering is null && ExitTime(position, velocity, mouth, advance, -inward) is { } approach &&
                        (hit is null || approach < advance))
                    {
                        advance = approach;
                        transition = EventKind.CavernEntering;
                    }
                    if ((entering is not null || atEdge) && EntryTime(position, velocity, mouth, advance, -inward) is { } miss &&
                        (hit is null || miss < advance))
                    {
                        advance = miss;
                        transition = EventKind.CavernMiss;
                    }
                }
                if (!breaks && depth > 0 && EntryTime(position, velocity, rings[depth - 1].Inner - spec.BallRadius - skin, advance)
                    is { } entry && (hit is null || entry < advance))
                {
                    advance = entry;
                    ringId = depth - 1;
                    transition = EventKind.CavernReturn;
                }

                if (!breaks && exteriorExit >= 0)
                {
                    double speedSquared = Vec.Dot(velocity, velocity);
                    double closest = speedSquared > 0 ? Math.Clamp(-Vec.Dot(position, velocity) / speedSquared, 0, advance) : 0;
                    if ((position + velocity * closest).Length < rings[^1].Outer + spec.BallRadius - 1e-6)
                        exteriorExit = -1;
                }
                position += velocity * advance;
                if (envelope is { } radius && position.Length + spec.BallRadius > radius + 1e-9)
                    throw new PhysicsException(spec.Seed, tick, "Trajectory leaves the protected envelope.");
                elapsed += advance;
                double subtick = elapsed / Step;
                if (transition is { } kind)
                {
                    if (kind == EventKind.CavernEntering)
                    {
                        enteringIndex = events.Count;
                        entering = new(tick, subtick, kind, ringId, null, position, Vec.Zero, 0,
                            rings.Length - depth);
                        continue;
                    }
                    bool recordTransition = kind != EventKind.CavernMiss || atEdge;
                    atEdge = false;
                    if (kind == EventKind.CavernPass)
                    {
                        if (entering is null)
                            throw new PhysicsException(spec.Seed, tick, $"Untracked cavern entry at ring {ringId}.");
                        events.Insert(enteringIndex, entering);
                        depth++;
                        exposed = true;
                        if (depth == rings.Length) exteriorExit = events.Count;
                    }
                    else if (kind == EventKind.CavernReturn)
                    {
                        depth--;
                        exposed = false;
                    }
                    entering = null;
                    if (recordTransition)
                        events.Add(new(tick, subtick, kind, ringId, null, position, Vec.Zero,
                            kind == EventKind.CavernPass ? 0.72 : 0.28, rings.Length - depth));
                    continue;
                }
                if (hit is not { } impact) break;
                var normal = impact.Contact.Normal;
                double intensity = Math.Clamp(-Vec.Dot(velocity - impact.Contact.SurfaceVelocity, normal) / spec.MaximumSpeed, 0, 1);
                velocity = spec.SolConstantSpeed
                    ? ReflectSol(velocity, impact.Contact)
                    : Reflect(spec, velocity, impact.Contact);
                if (Vec.Dot(velocity - impact.Contact.SurfaceVelocity, normal) < -1e-8)
                    throw new PhysicsException(spec.Seed, tick, $"Unresolvable contact at ring {impact.Index}.");
                events.Add(new(tick, subtick, EventKind.Impact, impact.Index, null, position, normal, intensity, rings.Length - depth));
                if (impact.Index == depth)
                {
                    var ring = sol ? SolWall(walls[depth], spec.BallRadius, contraction + inward * elapsed) : walls[depth];
                    double edgeMargin = breaks ? Math.Max(0.17, Math.Asin(spec.BallRadius / ring.Inner)) :
                        Math.Asin(0.65 * spec.BallRadius / ring.Inner);
                    var aperture = ring.Aperture(begin + elapsed);
                    atEdge |= impact.Contact.AtOpeningEdge ||
                        aperture.Width > 0 && Math.Abs(Geometry.Wrapped(position.Angle - aperture.Center)) <=
                        aperture.Width / 2 + edgeMargin;
                    if (exposed)
                    {
                        exposed = false;
                        events.Add(new(tick, subtick, EventKind.CavernBlocked, depth, depth - 1, position, normal, intensity, rings.Length - depth));
                    }
                }
            }
            contraction = nextContraction;
        }
        if (exteriorExit >= 0)
            events[exteriorExit] = events[exteriorExit] with { Kind = EventKind.FinalEscape, Intensity = 1 };
        return new(sol ? Replay.SolVersion : breaks ? Replay.CurrentVersion : Replay.ContinuousCavernVersion,
            spec, motion.ToArray(), events.ToArray(), RadialMoves: moves?.ToArray());
    }

    private static Vec ReflectSol(Vec velocity, Geometry.Contact contact)
    {
        var normal = contact.Normal;
        double speed = velocity.Length;
        double wallNormalSpeed = Vec.Dot(contact.SurfaceVelocity, normal);
        var reflected = velocity - normal * (2 * (Vec.Dot(velocity, normal) - wallNormalSpeed));
        var direction = reflected.Length > 0 ? reflected / reflected.Length : normal;
        const double minimumNormal = 0.276; // sin(16°)
        double inward = Math.Clamp(Math.Max(minimumNormal, wallNormalSpeed / speed + 1e-7), 0, 1);
        if (Vec.Dot(direction, normal) >= inward)
            return direction * speed;

        var tangent = new Vec(-normal.Y, normal.X);
        double across = Math.CopySign(Math.Sqrt(1 - inward * inward), Vec.Dot(direction, tangent));
        return (normal * inward + tangent * across) * speed;
    }

    internal static double SolStepLimit(SimulationSpec spec) =>
        spec.SolEnvelopeRadius is not null ? spec.Velocity.Length * (spec.SolTightEnvelope ? 0.78 : 0.55) * Step :
            (spec.SolConstantSpeed ? spec.Velocity.Length * 0.80 : spec.MaximumSpeed * 0.16) * Step / 1.5;

    internal static double SolMinimumInner(SimulationSpec spec) =>
        spec.Rings[0].Inner * (spec.SolTightEnvelope ? 0.67 : 1);

    internal static double SolSpinOffset(SimulationSpec spec, Ring ring)
    {
        double corner = spec.Rings[0].Inner / 0.42 * Math.Sqrt(1 + 256.0 / 81);
        return ring.Inner - corner - ring.Thickness;
    }

    internal static double SolTarget(SimulationSpec spec, int depth) =>
        (spec.SolConstantSpeed ? 1 : 0.9) * (spec.Rings[depth].Radius - spec.Rings[0].Radius) +
        spec.Rings[0].Inner - SolMinimumInner(spec);

    internal static Ring SolWall(Ring ring, double ball, double contraction)
    {
        double radius = ring.Radius - contraction;
        double clear = 2 * Math.Asin(1.06 * ball / (radius - ring.Thickness / 2));
        return ring with { Radius = radius, GapWidth = Math.Max(ring.GapWidth, clear) };
    }
}
