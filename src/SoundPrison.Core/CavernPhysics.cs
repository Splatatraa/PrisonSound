namespace SoundPrison.Core;

public static partial class Physics
{
    private static Replay RunCavern(SimulationSpec spec, bool captureMotion, CancellationToken cancellation)
    {
        var rings = spec.Rings;
        bool breaks = spec.BreakCavernRings;
        var walls = breaks ? rings.Select((_, index) => spec.CavernWall(index)).ToArray() : rings;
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
            velocity = Integrate(spec, velocity, horizon);
            double elapsed = 0;
            for (int iteration = 0; elapsed < horizon; iteration++)
            {
                if (iteration == ContactBudget)
                    throw new PhysicsException(spec.Seed, tick, "Cavern contact budget exhausted.");
                if (captureMotion) motion.Add(new(begin + elapsed, position, velocity));
                double limit = horizon - elapsed;
                var (first, last) = Candidates(rings, position, velocity, limit, spec.BallRadius + skin);
                if (breaks)
                {
                    first = Math.Max(first, depth);
                    last = Math.Min(last, depth + 1);
                }
                Hit? hit = null;
                for (int i = first; i < last; i++)
                {
                    var contact = FirstContact(spec, tick, i, position, velocity, begin + elapsed, hit?.Time ?? limit,
                        skin, walls[i]);
                    if (contact is { } next && (hit is null || next.Time < hit.Value.Time))
                        hit = next;
                }

                double advance = hit?.Time ?? limit;
                EventKind? transition = null;
                int ringId = depth;
                if (depth < rings.Length)
                {
                    var ring = rings[depth];
                    if (ExitTime(position, velocity, ring.Outer + spec.BallRadius + skin, advance) is { } exit &&
                        (hit is null || exit < advance))
                    {
                        advance = exit;
                        transition = EventKind.CavernPass;
                    }
                    double mouth = ring.Inner - spec.BallRadius - skin;
                    if (entering is null && ExitTime(position, velocity, mouth, advance) is { } approach &&
                        (hit is null || approach < advance))
                    {
                        advance = approach;
                        transition = EventKind.CavernEntering;
                    }
                    if ((entering is not null || atEdge) && EntryTime(position, velocity, mouth, advance) is { } miss &&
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
                velocity = Reflect(spec, velocity, impact.Contact);
                if (Vec.Dot(velocity - impact.Contact.SurfaceVelocity, normal) < -1e-8)
                    throw new PhysicsException(spec.Seed, tick, $"Unresolvable contact at ring {impact.Index}.");
                events.Add(new(tick, subtick, EventKind.Impact, impact.Index, null, position, normal, intensity, rings.Length - depth));
                if (impact.Index == depth)
                {
                    var ring = walls[depth];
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
        }
        if (exteriorExit >= 0)
            events[exteriorExit] = events[exteriorExit] with { Kind = EventKind.FinalEscape, Intensity = 1 };
        return new(breaks ? Replay.CurrentVersion : Replay.ContinuousCavernVersion, spec, motion.ToArray(), events.ToArray());
    }
}
