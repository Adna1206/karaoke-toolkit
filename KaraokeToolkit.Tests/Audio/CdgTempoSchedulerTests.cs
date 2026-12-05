using KaraokeToolkit.Core.Audio.Adjustment;

namespace KaraokeToolkit.Tests.Audio;

public class CdgTempoSchedulerTests
{
    [Theory]
    [InlineData(50, 32, 14)]
    [InlineData(100, 16, 7)]
    [InlineData(200, 8, 3)]
    public void PreservesEveryByteAndFillsUnusedSlotsWithZero(int tempo, int count, int slot)
    {
        var source = Packets(16, 7);
        // Upper bits, reserved commands, and payloads in an otherwise blank packet are significant.
        source[7 * 24] = 0;
        source[7 * 24 + 23] = 0xff;
        var schedule = Plan(source, tempo);
        Assert.True(schedule.CanApply, schedule.Problem);
        Assert.Equal(1, schedule.CommandCount);
        Assert.Equal(count, schedule.OutputPacketCount);
        var expected = new byte[count * 24];
        source.AsSpan(7 * 24, 24).CopyTo(expected.AsSpan(slot * 24));
        Assert.Equal(expected, schedule.Render(source));
        if (tempo == 100)
        {
            Assert.Equal(0m, schedule.MinimumWorstShiftMilliseconds);
            Assert.Null(schedule.WorstEarlyAtMilliseconds);
            Assert.Null(schedule.WorstLateAtMilliseconds);
        }
    }

    [Fact]
    public void MinimizesWorstErrorOnBothSidesOfADenseRun()
    {
        var source = Packets(16, 6, 7, 8, 9, 10);
        var schedule = Plan(source, 200);
        Assert.True(schedule.CanApply, schedule.Problem);
        Assert.Equal(10m / 3, schedule.MinimumWorstShiftMilliseconds);
        Assert.Equal(10m / 3, schedule.WorstEarlyMilliseconds);
        Assert.Equal(10m / 3, schedule.WorstLateMilliseconds);
        Assert.Equal(10m, schedule.WorstEarlyAtMilliseconds);
        Assert.Equal(50m / 3, schedule.WorstLateAtMilliseconds);
        Assert.Equal(new[] { 2, 3, 4, 5, 6 }, schedule.Slots);
        byte[] output = schedule.Render(source);
        Assert.Equal(source[144..264], output[48..168]);
        var blocked = Plan(source, 200, tolerance: 3);
        Assert.False(blocked.CanApply);
        Assert.Equal(schedule.MinimumWorstShiftMilliseconds, blocked.MinimumWorstShiftMilliseconds);
        Assert.Throws<InvalidOperationException>(() => blocked.Render(source));
    }

    [Fact]
    public void RetainsScaledDurationAndReturnsToIdealTimeAfterCatchUp()
    {
        var source = Packets(31, 6, 7, 8, 9, 10, 22);
        var bounded = Plan(source, 200, tolerance: 4, catchUp: true, maximumLate: 0);
        Assert.True(bounded.CanApply);
        Assert.False(bounded.UsedCatchUp);
        var catchUp = Plan(source, 200, tolerance: 2, catchUp: true, maximumLate: 7);
        Assert.True(catchUp.CanApply, catchUp.Problem);
        Assert.True(catchUp.UsedCatchUp);
        Assert.Equal(16, catchUp.OutputPacketCount);
        Assert.Equal(new[] { 3, 4, 5, 6, 7, 11 }, catchUp.Slots);
        Assert.Equal(0m, catchUp.WorstEarlyMilliseconds);
        Assert.Null(catchUp.WorstEarlyAtMilliseconds);
        Assert.Equal(20m / 3, catchUp.WorstLateMilliseconds);
        Assert.Equal(50m / 3, catchUp.WorstLateAtMilliseconds);
        Assert.Equal(10m / 3, catchUp.MinimumWorstShiftMilliseconds);
        var tooLate = Plan(source, 200, tolerance: 2, catchUp: true, maximumLate: 6);
        Assert.Contains("lateness", tooLate.Problem);
        Assert.Equal(catchUp.WorstLateMilliseconds, tooLate.WorstLateMilliseconds);

        var end = Plan(Packets(14, 6, 7, 8, 9, 10), 200, tolerance: 2, catchUp: true, maximumLate: 7);
        Assert.False(end.CanApply);
        Assert.Contains("ends", end.Problem);
        // 7.5 scaled slots admit a command at slot 7. Exactly 7 scaled slots above do not.
        var fractionalEnd = Plan(Packets(15, 6, 7, 8, 9, 10), 200, tolerance: 2, catchUp: true, maximumLate: 7);
        Assert.True(fractionalEnd.CanApply, fractionalEnd.Problem);
        Assert.Equal(7, fractionalEnd.Slots[^1]);
    }

    [Fact]
    public void ComparesTimingLimitsAgainstTheExactFractionalPacketDuration()
    {
        var source = Packets(16, 6, 7, 8);
        const decimal belowOneSlot = 3.3333333333333333333333333333m;
        const decimal aboveOneSlot = 3.3333333333333333333333333334m;
        Assert.False(Plan(source, 200, tolerance: belowOneSlot).CanApply);
        Assert.True(Plan(source, 200, tolerance: aboveOneSlot).CanApply);
        Assert.False(Plan(source, 200, tolerance: 0, catchUp: true, maximumLate: belowOneSlot).CanApply);
        Assert.True(Plan(source, 200, tolerance: 0, catchUp: true, maximumLate: aboveOneSlot).CanApply);
    }

    [Fact]
    public void ReportsInsufficientTransportCapacityAndHighestSupportedGridSpeed()
    {
        var source = Packets(10, 0, 1, 2, 3, 4, 5, 6, 7, 8);
        var schedule = Plan(source, 200, catchUp: true);
        Assert.False(schedule.CanApply);
        Assert.Contains("5 slots for 9", schedule.Problem);
        Assert.Null(schedule.MinimumWorstShiftMilliseconds);
        Assert.Equal(124.9m, schedule.MaximumSupportedTempoPercent);
        Assert.True(Plan(source, 124.9m).CanApply);
        Assert.False(Plan(source, 125).CanApply);
    }

    [Fact]
    public void ExactTimingCanBeFeasibleAtAnIsolatedFractionalSpeed()
    {
        var source = Packets(20, 15);
        var schedule = Plan(source, 187.5m, tolerance: 0);
        Assert.True(schedule.CanApply);
        Assert.Equal(187.5m, schedule.MaximumSupportedTempoPercent);
        Assert.Equal(11, schedule.OutputPacketCount);
        Assert.Equal(8, Assert.Single(schedule.Slots));
        Assert.False(Plan(source, 187.4m, tolerance: 0).CanApply);
        Assert.False(Plan(source, 187.6m, tolerance: 0).CanApply);
    }

    [Fact]
    public void ValidatesInputAndHonorsCancellationEvenForAllBlankGraphics()
    {
        Assert.Throws<InvalidDataException>(() => Plan([], 100));
        Assert.Throws<InvalidDataException>(() => Plan(new byte[25], 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => Plan(Packets(1), 100.01m));
        var schedule = Plan(Packets(1), 50, tolerance: 0);
        Assert.Equal(200m, schedule.MaximumSupportedTempoPercent);
        Assert.Equal(0m, schedule.MinimumWorstShiftMilliseconds);
        Assert.Equal(new byte[48], schedule.Render(Packets(1)));
        var cancelled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => CdgTempoScheduler.Read(Packets(1), cancelled));
        Assert.Throws<OperationCanceledException>(() => schedule.Render(Packets(1), cancelled));
    }

    [Fact]
    public void MatchesExhaustiveMinimaxPlacementOnSmallTracks()
    {
        const int inputCount = 7;
        foreach (int speed in new[] { 777, 1499, 2000 })
        {
            int outputCount = (inputCount * 1000 + speed - 1) / speed;
            for (int mask = 0; mask < 1 << inputCount; mask++)
            {
                int[] indices = Positions(mask, inputCount);
                var schedule = Plan(Packets(inputCount, indices), speed / 10m, tolerance: 1000);
                long? best = null;
                for (int outputMask = 0; outputMask < 1 << outputCount; outputMask++)
                {
                    int[] slots = Positions(outputMask, outputCount);
                    if (slots.Length != indices.Length) continue;
                    long shift = slots.Zip(indices, (slot, index) => Math.Abs((long)slot * speed - index * 1000))
                        .DefaultIfEmpty().Max();
                    if (best == null || shift < best) best = shift;
                }
                Assert.Equal(best.HasValue, schedule.CanApply);
                Assert.Equal(best * 10m / (3 * speed), schedule.MinimumWorstShiftMilliseconds);
                if (best.HasValue)
                {
                    Assert.Equal(indices.Length, schedule.Slots.Length);
                    Assert.True(schedule.Slots.SequenceEqual(schedule.Slots.Order().Distinct()));
                    Assert.Equal(schedule.MinimumWorstShiftMilliseconds,
                        Math.Max(schedule.WorstEarlyMilliseconds!.Value, schedule.WorstLateMilliseconds!.Value));
                }
            }
        }
    }

    [Fact]
    public void HighestSpeedAgreesWithEveryGridCandidateForMixedDensityTracks()
    {
        var random = new Random(763);
        for (int sample = 0; sample < 40; sample++)
        {
            int count = random.Next(10, 60);
            int[] indices = Enumerable.Range(0, count).Where(_ => random.Next(3) != 0).ToArray();
            decimal tolerance = (sample % 5) * 0.7m;
            var result = Plan(Packets(count, indices), 100, tolerance);
            int highest = Enumerable.Range(1000, 1001).Last(speed =>
            {
                int slot = -1;
                foreach (int index in indices)
                {
                    decimal ideal = index * 1000m / speed;
                    slot = Math.Max(slot + 1, (int)decimal.Ceiling(ideal - tolerance * 0.3m));
                    if (slot > ideal + tolerance * 0.3m) return false;
                }
                return slot < decimal.Ceiling(count * 1000m / speed);
            });
            Assert.Equal(highest / 10m, result.MaximumSupportedTempoPercent);
        }
    }

    private static int[] Positions(int mask, int count) =>
        Enumerable.Range(0, count).Where(i => (mask & (1 << i)) != 0).ToArray();

    private static CdgTempoSchedule Plan(byte[] source, decimal tempo, decimal tolerance = 20,
        bool catchUp = false, decimal maximumLate = 100)
        => CdgTempoScheduler.Plan(source, tempo, tolerance, catchUp, maximumLate);

    private static byte[] Packets(int count, params int[] indices)
    {
        var source = new byte[count * 24];
        foreach (int index in indices)
        {
            source[index * 24] = 9;
            source[index * 24 + 1] = 6;
            source[index * 24 + 4] = (byte)(index + 1);
        }
        return source;
    }
}
