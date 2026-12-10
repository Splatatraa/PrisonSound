namespace SoundPrison.Core;

public sealed class PhysicsException(ulong seed, int tick, string reason)
    : Exception($"Seed {seed}, tick {tick}: {reason}")
{
    public ulong Seed { get; } = seed;
    public int Tick { get; } = tick;
}

public static class Geometry
{
    internal readonly record struct Contact(double Distance, Vec Normal, Vec SurfaceVelocity, bool AtOpeningEdge = false);

    public static double Wrapped(double angle) => Math.IEEERemainder(angle, Math.Tau);

    public static double OpeningOffset(Ring ring, double time, double angle)
    {
        double offset = Math.Abs(Wrapped(angle - ring.Aperture(time).Center));
        return ring.Double ? Math.Min(offset, Math.PI - offset) : offset;
    }

    internal static Contact Nearest(Ring ring, double time, Vec p, double radialSpeed = 0)
    {
        var aperture = ring.Aperture(time);
        double local = Wrapped(p.Angle - aperture.Center);
        if (ring.Double)
            local = Math.IEEERemainder(local, Math.PI);
        double half = aperture.Width / 2;
        if (Math.Abs(local) >= half)
        {
            double radius = p.Length;
            Vec outward = radius > 0 ? p / radius : new(1, 0);
            if (radius < ring.Inner)
                return Arc(ring, time, ring.Inner - radius, outward * -1, outward * ring.Inner, outward * radialSpeed);
            if (radius > ring.Outer)
                return Arc(ring, time, radius - ring.Outer, outward, outward * ring.Outer, outward * radialSpeed);
            return new(0, outward, Vec.Zero);
        }

        double center = p.Angle - local;
        var left = Side(ring, p, center - half, -1, aperture.LeftRate, radialSpeed);
        var right = Side(ring, p, center + half, 1, aperture.RightRate, radialSpeed);
        return left.Distance <= right.Distance ? left : right;
    }

    private static Contact Arc(Ring ring, double time, double distance, Vec normal, Vec surface, Vec radial)
        => new(distance, normal, new Vec(-surface.Y, surface.X) * ring.SideRate(time, 0) + radial);

    private static Contact Side(Ring ring, Vec p, double angle, int side, double rate, double radialSpeed)
    {
        var axis = Vec.Polar(1, angle);
        var point = axis * Math.Clamp(Vec.Dot(p, axis), ring.Inner, ring.Outer);
        var separation = p - point;
        var distance = separation.Length;
        var normal = distance > 0 ? separation / distance : new Vec(-axis.Y, axis.X) * -side;
        return new(distance, normal, new Vec(-point.Y, point.X) * rate + axis * radialSpeed, true);
    }
}

public static partial class Physics
{
    private const double Step = 1.0 / SimulationSpec.TickRate;
    private const int ContactBudget = 32;
    private const int AdvanceBudget = 768;
    private readonly record struct Hit(double Time, int Index, Geometry.Contact Contact);

    public static Replay Run(SimulationSpec spec, bool captureMotion = true, CancellationToken cancellation = default)
    {
        spec.Validate();
        if (spec.Bands is { } bands)
            return RunBands(spec, bands, captureMotion, cancellation);
        if (spec.Variant is Variant.Cavern or Variant.Sol)
            return RunCavern(spec, captureMotion, cancellation);
        int tickCount = (int)Math.Ceiling(spec.Duration * SimulationSpec.TickRate);
        var events = new List<SimulationEvent>();
        var motion = new List<Motion>(captureMotion ? tickCount + 128 : 0);
        var rings = spec.Rings;
        var active = Enumerable.Repeat(true, rings.Length).ToArray();
        int remaining = rings.Length;
        Vec position = spec.Position, velocity = spec.Velocity;
        double skin = spec.BallRadius * 0.00015;
        for (int tick = 0; tick < tickCount; tick++)
        {
            if ((tick & 127) == 0)
                cancellation.ThrowIfCancellationRequested();
            double begin = tick * Step;
            double horizon = Math.Min(Step, spec.Duration - begin);
            velocity = Integrate(spec, velocity, horizon);
            double elapsed = 0;
            for (int iteration = 0; elapsed < horizon; iteration++)
            {
                if (iteration == ContactBudget)
                    throw new PhysicsException(spec.Seed, tick, "Contact budget exhausted.");
                if (!position.Finite || !velocity.Finite)
                    throw new PhysicsException(spec.Seed, tick, "Nonfinite position or velocity.");
                if (captureMotion)
                    motion.Add(new(begin + elapsed, position, velocity));
                double limit = horizon - elapsed;
                var (first, last) = Candidates(rings, position, velocity, limit, spec.BallRadius + skin);
                Hit? hit = null;
                int crossing = -1;
                double crossingTime = limit;
                if (remaining > 0)
                {
                    for (int i = first; i < last; i++)
                    {
                        if (!active[i])
                            continue;
                        double? exit = ExitTime(position, velocity, rings[i].Outer + spec.BallRadius + skin, crossingTime);
                        if (exit is { } time && (crossing < 0 || time < crossingTime))
                        {
                            crossing = i;
                            crossingTime = time;
                        }
                        var contact = FirstContact(spec, tick, i, position, velocity, begin + elapsed,
                            Math.Min(hit?.Time ?? limit, crossingTime), skin);
                        if (contact is { } found && (hit is null || found.Time < hit.Value.Time))
                            hit = found;
                    }
                }

                if (hit is { } impact && (crossing < 0 || impact.Time <= crossingTime))
                {
                    position += velocity * impact.Time;
                    elapsed += impact.Time;
                    var normal = impact.Contact.Normal;
                    var relative = velocity - impact.Contact.SurfaceVelocity;
                    var inward = Vec.Dot(relative, normal);
                    var reflected = Reflect(spec, velocity, impact.Contact);
                    if (Vec.Dot(reflected - impact.Contact.SurfaceVelocity, normal) < -1e-8)
                        throw new PhysicsException(spec.Seed, tick, $"Unresolvable contact at ring {rings[impact.Index].Id}.");
                    velocity = reflected;
                    events.Add(new(tick, elapsed / Step, EventKind.Impact, rings[impact.Index].Id, null, position, normal,
                        Math.Clamp(-inward / spec.MaximumSpeed, 0, 1), remaining));
                    continue;
                }

                double advance = crossing < 0 ? limit : crossingTime;
                position += velocity * advance;
                elapsed += advance;
                if (crossing < 0)
                    break;

                var ring = rings[crossing];
                active[crossing] = false;
                remaining--;
                events.Add(new(tick, elapsed / Step, EventKind.Crossing, ring.Id, null, position, Vec.Zero, 0.72, remaining));
                int chain = ring.ChainCount;
                for (int next = crossing + 1; next < rings.Length - 1 && chain > 0; next++)
                {
                    if (!active[next])
                        continue;
                    active[next] = false;
                    chain--;
                    remaining--;
                    events.Add(new(tick, elapsed / Step, EventKind.Chain, rings[next].Id, ring.Id, position, Vec.Zero, 0.82, remaining));
                }
                if (remaining == 0)
                    events.Add(new(tick, elapsed / Step, EventKind.FinalEscape, ring.Id, null, position, Vec.Zero, 1, 0));
            }
        }
        return new(1, spec, motion.ToArray(), events.ToArray());
    }

    private static Vec Reflect(SimulationSpec spec, Vec velocity, Geometry.Contact contact)
    {
        var normal = contact.Normal;
        var relative = velocity - contact.SurfaceVelocity;
        double inward = Vec.Dot(relative, normal);
        var tangent = relative - normal * inward;
        var reflected = contact.SurfaceVelocity + tangent * (1 - spec.Friction) - normal * (inward * spec.Restitution);
        if (reflected.Length <= spec.MaximumSpeed) return reflected;
        double normalSpeed = Math.Clamp(Vec.Dot(reflected, normal), -spec.MaximumSpeed, spec.MaximumSpeed);
        var tangentialVelocity = reflected - normal * Vec.Dot(reflected, normal);
        double tangentLimit = Math.Sqrt(Math.Max(0, spec.MaximumSpeed * spec.MaximumSpeed - normalSpeed * normalSpeed));
        return normal * normalSpeed + (tangentialVelocity.Length > tangentLimit
            ? tangentialVelocity * (tangentLimit / tangentialVelocity.Length) : tangentialVelocity);
    }

    private static Vec Integrate(SimulationSpec spec, Vec velocity, double step)
    {
        velocity = (velocity + spec.Gravity * step) * Math.Exp(-spec.Drag * step);
        double speed = velocity.Length;
        if (speed == 0)
            return velocity;
        if (speed < spec.MinimumSpeed)
            return velocity * (Math.Min(spec.MinimumSpeed, speed + spec.Acceleration * step) / speed);
        return speed > spec.MaximumSpeed ? velocity * (spec.MaximumSpeed / speed) : velocity;
    }

    private static (int First, int Last) Candidates(Ring[] rings, Vec p, Vec v, double time, double padding)
    {
        double square = Vec.Dot(v, v);
        double closest = square == 0 ? 0 : Math.Clamp(-Vec.Dot(p, v) / square, 0, time);
        double inner = (p + v * closest).Length - padding;
        double outer = Math.Max(p.Length, (p + v * time).Length) + padding;
        int low = 0, high = rings.Length;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (rings[middle].Outer < inner)
                low = middle + 1;
            else
                high = middle;
        }
        int first = low;
        while (low < rings.Length && rings[low].Inner <= outer)
            low++;
        return (first, low);
    }

    private static double? ExitTime(Vec p, Vec v, double radius, double limit, double radialSpeed = 0)
    {
        double c = Vec.Dot(p, p) - radius * radius;
        double a = Vec.Dot(v, v) - radialSpeed * radialSpeed;
        if (c >= 0)
            return null;
        var end = p + v * limit;
        double endRadius = radius + limit * radialSpeed;
        if (Vec.Dot(end, end) < endRadius * endRadius)
            return null;
        double b = Vec.Dot(p, v) - radius * radialSpeed;
        // A shrinking wall can cross the ball even when its radial speed exceeds the ball's speed.
        if (a <= 0 && b <= 0)
            return null;
        double root = Math.Sqrt(Math.Max(0, b * b - a * c));
        double t = b >= 0 ? -c / (root + b) : (root - b) / a;
        return t <= limit ? t : null;
    }

    private static Hit? FirstContact(SimulationSpec spec, int tick, int index, Vec p, Vec v,
        double time, double limit, double skin, Ring? moving = null, double radialSpeed = 0)
    {
        var ring = moving ?? spec.Rings[index];
        double bound = v.Length + ring.MaxEdgeSpeed + Math.Abs(radialSpeed);
        if (bound < 1e-12)
            return null;
        double elapsed = 0;
        for (int iteration = 0; iteration < AdvanceBudget; iteration++)
        {
            var wall = radialSpeed == 0 ? ring : ring with { Radius = ring.Radius + radialSpeed * elapsed };
            var contact = Geometry.Nearest(wall, time + elapsed, p + v * elapsed, radialSpeed);
            double clearance = contact.Distance - spec.BallRadius;
            if (clearance <= 0)
                throw new PhysicsException(spec.Seed, tick, $"Solid overlap at ring {ring.Id}.");
            if (clearance <= skin && Vec.Dot(v - contact.SurfaceVelocity, contact.Normal) < -1e-9)
                return new(elapsed, index, contact);
            double safeDistance = clearance * 0.82;
            double rest = limit - elapsed;
            if (rest <= safeDistance / bound)
                return null;
            elapsed += safeDistance / bound;
        }
        throw new PhysicsException(spec.Seed, tick, $"Continuous search exhausted near ring {ring.Id}.");
    }
}
