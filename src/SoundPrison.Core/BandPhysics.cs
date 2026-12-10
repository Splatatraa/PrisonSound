namespace SoundPrison.Core;

public static partial class Physics
{
    private const double OpeningSeconds = 0.28;
    private const double ClosingSeconds = 0.36;

    private static Replay RunBands(SimulationSpec spec, BandSettings settings, bool captureMotion, CancellationToken cancellation)
    {
        int ticks = (int)Math.Ceiling(spec.Duration * SimulationSpec.TickRate);
        var motion = new List<Motion>(captureMotion ? ticks + 128 : 0);
        var gates = new List<GateSpan>();
        var events = new List<SimulationEvent>();
        var closed = spec.Rings.Select(ring => ring with { Gate = new(0, ring.Id, ring.Phase, 0, 0) }).ToArray();
        int band = 0, remaining = settings.Layers.Sum(), tick = 0;
        var position = spec.Position;
        var velocity = spec.Velocity;
        double skin = spec.BallRadius * 0.00015;
        double angle = 0, aperture = 0, started = -1, passedAt = -1, nextTry = 0;
        bool outside = false, closing = false, closingAnnounced = false, final = false;
        for (; tick < ticks; tick++)
        {
            if ((tick & 127) == 0) cancellation.ThrowIfCancellationRequested();
            double begin = tick * Step;
            double horizon = Math.Min(Step, spec.Duration - begin);
            var wall = spec.Rings[band];
            if (!final && started < 0 && begin >= Math.Max(nextTry, settings.Targets[band] - 0.76))
            {
                (angle, double predicted) = AimGate(spec, closed, band, tick, position, velocity, skin, settings.Targets[band]);
                // Allow a slight, deterministic geometric variation without steering the ball.
                angle += wall.Phase * 0.055;
                started = begin;
                nextTry = Math.Max(begin + 1.55, predicted + 0.60);
                events.Add(new(tick, 0, EventKind.GateOpening, band, null, position, Vec.Zero, 0.2, remaining));
            }

            if (!final && started >= 0 && (outside ? begin >= passedAt + Hold(band, spec.Duration) : begin >= nextTry))
                closing = true;
            double from = Smooth(aperture) * wall.GapWidth;
            double radial = position.Length;
            // Conservatively reserve the entire swept radial interval for this tick.
            double guard = spec.BallRadius + skin + spec.MaximumSpeed * horizon;
            bool nearBand = radial >= wall.Inner - guard && radial <= wall.Outer + guard;
            if (!final && started >= 0)
            {
                if (!closing) aperture = Math.Min(1, aperture + horizon / OpeningSeconds);
                else if (!nearBand)
                {
                    if (!closingAnnounced)
                    {
                        events.Add(new(tick, 0, EventKind.GateClosing, band, null, position, Vec.Zero, 0.32, remaining));
                        closingAnnounced = true;
                    }
                    aperture = Math.Max(0, aperture - horizon / ClosingSeconds);
                }
            }
            double to = Smooth(aperture) * wall.GapWidth;
            GateSpan? span = from > 0 || to > 0 ? new(tick, band, angle, from, to) : null;
            if (span is not null && captureMotion) gates.Add(span);
            if (!final) velocity = Integrate(spec, velocity, horizon);
            var moving = span is null ? null : wall with { Gate = span };
            double elapsed = 0;
            for (int iteration = 0; elapsed < horizon; iteration++)
            {
                if (iteration == ContactBudget)
                    throw new PhysicsException(spec.Seed, tick, "Band contact budget exhausted.");
                if (captureMotion) motion.Add(new(begin + elapsed, position, velocity));
                double limit = horizon - elapsed;
                Hit? hit = BandContact(spec, closed, tick, position, velocity, begin + elapsed, limit, skin, band, moving);
                double advance = hit?.Time ?? limit;
                if (started >= 0 && !final)
                {
                    double? crossing = outside
                        ? EntryTime(position, velocity, wall.Inner - spec.BallRadius - skin, advance)
                        : ExitTime(position, velocity, wall.Outer + spec.BallRadius + skin, advance);
                    if (crossing is { } time && (hit is null || time < advance))
                    {
                        var at = position + velocity * time;
                        double offset = (elapsed + time) / Step;
                        if (outside)
                        {
                            outside = false;
                            closing = false;
                            closingAnnounced = false;
                            nextTry = begin + 0.8;
                            events.Add(new(tick, offset, EventKind.BandReturn, band, null, at, Vec.Zero, 0.35, remaining));
                        }
                        else if (band == spec.Rings.Length - 1)
                        {
                            final = true;
                            remaining = 0;
                            events.Add(new(tick, offset, EventKind.FinalEscape, band, null, at, Vec.Zero, 1, remaining));
                        }
                        else
                        {
                            outside = true;
                            closing = false;
                            closingAnnounced = false;
                            passedAt = begin + elapsed + time;
                            events.Add(new(tick, offset, EventKind.BandExit, band, null, at, Vec.Zero, 0.72, remaining));
                        }
                        position = at;
                        elapsed += time;
                        continue;
                    }
                }

                position += velocity * advance;
                elapsed += advance;
                if (hit is not { } impact) break;
                var normal = impact.Contact.Normal;
                var relative = velocity - impact.Contact.SurfaceVelocity;
                double strength = Math.Clamp(-Vec.Dot(relative, normal) / spec.MaximumSpeed, 0, 1);
                velocity = Reflect(spec, velocity, impact.Contact);
                if (Vec.Dot(velocity - impact.Contact.SurfaceVelocity, normal) < -1e-8)
                    throw new PhysicsException(spec.Seed, tick, $"Unresolvable contact at ring {impact.Index}.");
                events.Add(new(tick, elapsed / Step, EventKind.Impact, impact.Index, null, position, normal, strength, remaining));
            }
            if (!final && closing && aperture == 0 && started >= 0)
            {
                if (outside) remaining -= settings.Layers[band];
                events.Add(new(tick, horizon / Step, outside ? EventKind.BandCleared : EventKind.GateClosed,
                    band, null, position, Vec.Zero, 0.36, remaining));
                if (outside) band++;
                outside = false;
                closing = closingAnnounced = false;
                started = -1;
                nextTry = begin + 0.24;
            }
        }
        return new(Replay.BandVersion, spec, motion.ToArray(), events.ToArray(), gates.ToArray());
    }

    private static double Hold(int band, double duration) => duration <= 15 ? 0.66 + band * 0.13 :
        1.04 + (band % 3) * 0.16;
    private static double Smooth(double progress) => progress * progress * (3 - 2 * progress);

    private static Hit? BandContact(SimulationSpec spec, Ring[] closed, int tick, Vec position, Vec velocity,
        double time, double limit, double skin, int active, Ring? moving)
    {
        var (first, last) = Candidates(spec.Rings, position, velocity, limit, spec.BallRadius + skin);
        Hit? hit = null;
        for (int i = first; i < last; i++)
        {
            var contact = FirstContact(spec, tick, i, position, velocity, time, hit?.Time ?? limit,
                skin, i == active ? moving ?? closed[i] : closed[i]);
            if (contact is { } next && (hit is null || next.Time < hit.Value.Time))
                hit = next;
        }
        return hit;
    }

    // Predict closed-wall contacts on a copy of the state. Only the opening angle is chosen from the prediction.
    private static (double Angle, double Time) AimGate(SimulationSpec spec, Ring[] closed, int band, int tick,
        Vec position, Vec velocity, double skin, double target)
    {
        double best = double.PositiveInfinity;
        double angle = position.Angle, time = tick * Step + 0.8;
        int end = tick + SimulationSpec.TickRate * 3;
        for (int sample = tick; sample < end; sample++)
        {
            velocity = Integrate(spec, velocity, Step);
            double elapsed = 0;
            for (int i = 0; i < ContactBudget && elapsed < Step; i++)
            {
                var hit = BandContact(spec, closed, sample, position, velocity, sample * Step + elapsed,
                    Step - elapsed, skin, band, null);
                if (hit is not { } impact)
                {
                    position += velocity * (Step - elapsed);
                    break;
                }
                position += velocity * impact.Time;
                elapsed += impact.Time;
                double at = sample * Step + elapsed;
                if (impact.Index == band && at >= tick * Step + OpeningSeconds + 0.025)
                {
                    double error = Math.Abs(at + 0.38 - target);
                    if (error < best) (best, angle, time) = (error, position.Angle, at);
                    if (at + 0.38 >= target) return (angle, time);
                }
                velocity = Reflect(spec, velocity, impact.Contact);
            }
        }
        return (angle, time);
    }

    private static double? EntryTime(Vec position, Vec velocity, double radius, double limit, double radialSpeed = 0)
    {
        double a = Vec.Dot(velocity, velocity) - radialSpeed * radialSpeed;
        double b = Vec.Dot(position, velocity) - radius * radialSpeed;
        double c = Vec.Dot(position, position) - radius * radius;
        double discriminant = b * b - a * c;
        if (c <= 0 || a <= 0 || b >= 0 || discriminant < 0) return null;
        double time = c / (-b + Math.Sqrt(discriminant));
        return time <= limit ? time : null;
    }
}
