using KaraokeToolkit.Core.Archives;

namespace KaraokeToolkit.Core.Audio.Adjustment;

internal sealed record CdgTempoCommands(int PacketCount, int[] Indices);

internal sealed class CdgTempoSchedule(CdgTempoCommands commands, int outputPacketCount)
{
    public int InputPacketCount => commands.PacketCount;
    public int OutputPacketCount => outputPacketCount;
    public int CommandCount => commands.Indices.Length;
    public decimal? MinimumWorstShiftMilliseconds { get; internal set; }
    public decimal? WorstEarlyMilliseconds { get; internal set; }
    public decimal? WorstLateMilliseconds { get; internal set; }
    public decimal? WorstEarlyAtMilliseconds { get; internal set; }
    public decimal? WorstLateAtMilliseconds { get; internal set; }
    public decimal MaximumSupportedTempoPercent { get; internal set; }
    public bool UsedCatchUp { get; internal set; }
    public string? Problem { get; internal set; }
    public bool CanApply => Problem == null;
    internal int[] Slots { get; set; } = [];

    // The caller checks the approved source fingerprint before applying the plan.
    public byte[] Render(byte[] source, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!CanApply) throw new InvalidOperationException(Problem);
        const int packetSize = KaraokeArchive.CdgPacketSize;
        if (source.Length != (long)commands.PacketCount * packetSize)
            throw new InvalidDataException("CDG packet count changed since planning.");
        var output = new byte[checked(outputPacketCount * packetSize)];
        for (int i = 0; i < Slots.Length; i++)
        {
            if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            source.AsSpan(commands.Indices[i] * packetSize, packetSize).CopyTo(output.AsSpan(Slots[i] * packetSize));
        }
        return output;
    }
}
