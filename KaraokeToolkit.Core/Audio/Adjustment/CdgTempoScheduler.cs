using KaraokeToolkit.Core.Archives;

namespace KaraokeToolkit.Core.Audio.Adjustment;

internal static class CdgTempoScheduler
{
    // A speed of 1000 is 100.0%. Work in integer numerators of packet slots:
    // ideal = sourceIndex * 1000 / speed, error = (slot * speed - sourceIndex * 1000) / speed.
    private const int NormalSpeed = 1000;

    internal static CdgTempoCommands Read(byte[] source, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        const int packetSize = KaraokeArchive.CdgPacketSize;
        if (source.Length == 0 || source.Length % packetSize != 0)
            throw new InvalidDataException("CDG must contain complete 24-byte packets.");
        var indices = new List<int>();
        int count = source.Length / packetSize;
        for (int i = 0; i < count; i++)
        {
            if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            // A reserved command, channel bits or unknown payload must survive unchanged.
            if (source.AsSpan(i * packetSize, packetSize).ContainsAnyExcept((byte)0)) indices.Add(i);
        }
        return new(count, indices.ToArray());
    }

    internal static CdgTempoSchedule Plan(byte[] source, decimal tempoPercent, decimal toleranceMilliseconds,
        bool catchUp, decimal maximumLatenessMilliseconds, CancellationToken cancellationToken = default)
        => Plan(Read(source, cancellationToken), tempoPercent, toleranceMilliseconds, catchUp,
            maximumLatenessMilliseconds, cancellationToken);

    internal static CdgTempoSchedule Plan(CdgTempoCommands source, decimal tempoPercent, decimal toleranceMilliseconds,
        bool catchUp, decimal maximumLatenessMilliseconds, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tempoPercent is < 50 or > 200 || tempoPercent * 10 != decimal.Truncate(tempoPercent * 10))
            throw new ArgumentOutOfRangeException(nameof(tempoPercent), "Choose 50.0% to 200.0% in steps of 0.1%.");
        ArgumentOutOfRangeException.ThrowIfNegative(toleranceMilliseconds);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumLatenessMilliseconds);
        int speed = (int)(tempoPercent * 10);
        int count = OutputCount(source.PacketCount, speed);
        var tolerance = new TimingLimit(toleranceMilliseconds);
        var schedule = new CdgTempoSchedule(source, count)
        {
            MaximumSupportedTempoPercent = MaximumBoundedSpeed(source, tolerance, cancellationToken) / 10m
        };
        if (count < source.Indices.Length)
        {
            schedule.Problem = $"The scaled CDG has {count} slots for {source.Indices.Length} required packets.";
            return schedule;
        }
        if ((long)count * KaraokeArchive.CdgPacketSize > Array.MaxLength)
        {
            schedule.Problem = "The adjusted CDG exceeds the supported in-memory output size.";
            return schedule;
        }

        int slack = count - source.Indices.Length;
        long minimum = MinimumRadius(source.Indices, speed, slack, cancellationToken);
        schedule.MinimumWorstShiftMilliseconds = ToMilliseconds(minimum, speed);
        bool withinTolerance = minimum <= tolerance.Radius(speed);
        schedule.UsedCatchUp = catchUp && !withinTolerance;
        int[] slots = schedule.UsedCatchUp
            ? LateOnlySlots(source.Indices, speed, cancellationToken)
            : BoundedSlots(source.Indices, speed, slack, minimum, cancellationToken);
        long late = RecordStatistics(schedule, source.Indices, slots, speed, cancellationToken);

        if (!withinTolerance && !catchUp)
            schedule.Problem = "The minimum CDG timing shift exceeds the sync tolerance.";
        else if (slots.Length > 0 && slots[^1] >= count)
            schedule.Problem = "CDG commands cannot catch up before the scaled track ends.";
        else if (schedule.UsedCatchUp && late > new TimingLimit(maximumLatenessMilliseconds).Radius(speed))
            schedule.Problem = "The catch-up schedule exceeds the maximum allowed lateness.";

        if (schedule.CanApply) schedule.Slots = slots;
        return schedule;
    }

    private static int OutputCount(int count, int speed) => (int)(((long)count * NormalSpeed + speed - 1) / speed);
    private static long Target(int index) => (long)index * NormalSpeed;
    private static decimal ToMilliseconds(long numerator, int speed) => numerator * 10m / (3 * speed);
    private readonly struct TimingLimit
    {
        private readonly UInt128 numerator;
        private readonly UInt128 denominator;

        internal TimingLimit(decimal milliseconds)
        {
            // Use the exact decimal fraction. Rounding a repeating packet duration to a
            // decimal before comparing can accept a command fractionally outside its window.
            // The largest representable source at half speed lasts under one billion ms.
            milliseconds = Math.Min(milliseconds, 1_000_000_000m);
            Span<int> bits = stackalloc int[4];
            decimal.GetBits(milliseconds, bits);
            UInt128 mantissa = ((UInt128)(uint)bits[2] << 64) | ((UInt128)(uint)bits[1] << 32) | (uint)bits[0];
            numerator = mantissa * 3;
            denominator = 10; // 300 packets/second = 3/10 packet per millisecond.
            for (int i = 0; i < milliseconds.Scale; i++) denominator *= 10;
        }

        internal long Radius(int speed, int windows = 1) =>
            (long)(numerator * (uint)speed * (uint)windows / denominator);
    }

    private static long MinimumRadius(int[] indices, int speed, int slack, CancellationToken token)
    {
        // Subtract the ordinal from each slot. These adjusted positions must be nondecreasing
        // integers between 0 and slack. Every prefix peak and subsequent target must share
        // a grid point between their error intervals. The nearest legal midpoint minimizes
        // the radius of that pair; the largest of these radii makes every prefix feasible.
        long radius = 0, peak = long.MinValue;
        for (int i = 0; i < indices.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            long target = Target(indices[i]) - (long)i * speed;
            peak = Math.Max(peak, target);
            long midpoint = Math.Clamp((peak + target + speed) / (2 * speed), 0, slack) * speed;
            radius = Math.Max(radius, Math.Max(peak - midpoint, midpoint - target));
        }
        return radius;
    }

    private static int[] BoundedSlots(int[] indices, int speed, int slack, long radius, CancellationToken token)
    {
        var slots = new int[indices.Length];
        // Reserve the latest possible slot for each following command. Then place each
        // command as close as possible to its ideal time, favouring the earlier slot on ties.
        int latest = slack + indices.Length;
        for (int i = indices.Length - 1; i >= 0; i--)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            latest = (int)Math.Min(latest - 1, (Target(indices[i]) + radius) / speed);
            slots[i] = latest;
        }
        int previous = -1;
        for (int i = 0; i < indices.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            int nearest = (int)((2 * Target(indices[i]) + speed - 1) / (2 * speed));
            previous = slots[i] = Math.Clamp(nearest, previous + 1, slots[i]);
        }
        return slots;
    }

    private static int[] LateOnlySlots(int[] indices, int speed, CancellationToken token)
    {
        var slots = new int[indices.Length];
        int previous = -1;
        for (int i = 0; i < indices.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            int release = (int)((Target(indices[i]) + speed - 1) / speed);
            previous = slots[i] = Math.Max(previous + 1, release);
        }
        return slots;
    }

    private static long RecordStatistics(CdgTempoSchedule schedule, int[] indices, int[] slots, int speed,
        CancellationToken token)
    {
        long early = 0, late = 0;
        for (int i = 0; i < indices.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            long target = Target(indices[i]);
            long error = (long)slots[i] * speed - target;
            if (error < -early)
            {
                early = -error;
                schedule.WorstEarlyAtMilliseconds = ToMilliseconds(target, speed);
            }
            if (error > late)
            {
                late = error;
                schedule.WorstLateAtMilliseconds = ToMilliseconds(target, speed);
            }
        }
        schedule.WorstEarlyMilliseconds = ToMilliseconds(early, speed);
        schedule.WorstLateMilliseconds = ToMilliseconds(late, speed);
        return late;
    }

    private static int MaximumBoundedSpeed(CdgTempoCommands source, TimingLimit tolerance, CancellationToken token)
    {
        // Integer slot rounding can create isolated feasible rates, even at zero tolerance.
        // Search downwards, skipping only speeds excluded by a necessary spacing constraint.
        int[] indices = source.Indices;
        int candidate = 2 * NormalSpeed;
        if (indices.Length > 1)
            candidate = (int)Math.Min(candidate, (Target(source.PacketCount) - 1) / (indices.Length - 1));
        while (candidate > NormalSpeed)
        {
            token.ThrowIfCancellationRequested();
            int next = NextSpeed(source, candidate, tolerance, token);
            if (next == candidate) return candidate;
            candidate = next;
        }
        return NormalSpeed;
    }

    private static int NextSpeed(CdgTempoCommands source, int speed, TimingLimit tolerance, CancellationToken token)
    {
        int[] indices = source.Indices;
        int slack = OutputCount(source.PacketCount, speed) - indices.Length;
        long radius = tolerance.Radius(speed);
        long earliest = 0;
        int peak = -1;
        for (int i = 0; i < indices.Length; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            long target = Target(indices[i]);
            long lower = (Math.Max(0, target - radius) + speed - 1) / speed - i;
            if (lower > earliest)
            {
                earliest = lower;
                peak = i;
            }
            if (earliest > slack)
                return SpacingBound(speed, source.PacketCount - indices[peak], indices.Length - 1 - peak, tolerance);
            if (earliest > (target + radius) / speed - i)
            {
                if (peak < 0) return SpacingBound(speed, indices[i], i, tolerance);
                return SpacingBound(speed, indices[i] - indices[peak], i - peak, tolerance, windows: 2);
            }
        }
        return speed;
    }

    private static int SpacingBound(int speed, int sourceSpan, int requiredSlots, TimingLimit tolerance, int windows = 1)
    {
        // Two commands separated by N ordinal positions need at least N slots.
        // Their ideal time separation plus the available shifts must span that distance.
        bool EnoughSpacing(int rate) =>
            Target(sourceSpan) + tolerance.Radius(rate, windows) >= (long)requiredSlots * rate;
        int upper = speed - 1;
        if (EnoughSpacing(upper)) return upper;
        // This continuous spacing condition improves as the ideal time span grows at lower
        // speeds. Integer packet alignment is checked separately by NextSpeed.
        int lower = NormalSpeed;
        while (lower < upper)
        {
            int mid = (lower + upper + 1) / 2;
            if (EnoughSpacing(mid)) lower = mid;
            else upper = mid - 1;
        }
        return lower;
    }
}
