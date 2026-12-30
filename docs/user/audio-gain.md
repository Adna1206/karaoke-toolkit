# Audio Tools

## Normalize Audio Gain

Select audio files, karaoke ZIPs or folders in **Audio Tools → Normalize Audio Gain**.
The desktop preview opens directly. By default, each copy goes beside its input
with the planned gain in its name, such as `ABC-001 (Gain -3.25 dB).wav`.
Matching loose CDG files get the same suffix. ZIP member names stay unchanged.
Use **Browse** to keep original filenames in a separate output folder outside
the selected source folders. **Use input folders** restores the default.

The preview
shows each file's measured level, estimated output level and gain change. Changing
the settings reuses the measurements. **Refresh** reads the files again.

Both this preview and **Change Audio Key** show each filename as measurement
starts. The current level or duration appears when that file finishes.
You can edit settings during the scan. Selection and Apply wait until the
tool has checked all inputs and output conflicts.

| Mode | What it does |
| --- | --- |
| Match loudness | Targets integrated loudness in LUFS. The default is −16 LUFS with a −1 dBTP true-peak ceiling. Tracks that would exceed the ceiling receive less gain and are marked in the preview. |
| Normalize true peak | Targets the highest true peak in each track, measured in dBTP. |
| Adjust by dB | Applies the same signed gain adjustment to each track. An item is skipped when the requested adjustment would exceed the ceiling. |

Each adjustment uses a constant gain for the whole track. Output is
checked for decodability, duration, sample rate, channel count and true peak.
An encoder can raise the true peak. The target modes can lower gain and retry
to stay within the ceiling. The completion report gives the applied gain.
If a fixed adjustment encodes above the ceiling, that item fails.
Files with no measurable level for the chosen mode are skipped.

Supported file types are MP3, AAC in M4A or raw `.aac`, ALAC in M4A, PCM WAV,
FLAC, WMA Standard and Ogg Vorbis. Audio stays in its source format.
Adjusting lossy audio re-encodes it and may reduce quality. A zero-gain
copy retains the source bytes. Metadata and cover art are passed through
where supported by the output format.

For a karaoke ZIP, the tool measures the single audio track and replaces its
audio entry in a new ZIP. The archive must contain one supported audio file and
one CDG with the same filename stem. The rebuilt ZIP uses compatible
Deflate compression and preserves the CDG and other entries. Encrypted,
split or multi-track ZIPs are reported in the preview.

Matching CDG files are copied byte for byte as part of the same publication.
Some lossy containers can add encoder padding. Output whose decoded duration
differs from the source by more than 80 ms is rejected.
Conflicting names
within the batch are reported. Gain uses the [general output policy](file-workflow-features.md#review-existing-conversion-outputs).
Originals stay in their source folders.

The same operation is available through the [CLI](cli.md#normalize-audio-gain)
and [MCP](mcp.md#normalize-audio-gain). See [crash recovery](crash-recovery.md)
for interrupted runs.

## Change Audio Key

Open **Audio Tools → Change Audio Key** and enter a whole-number shift
from −12 to +12 semitones. A negative value lowers the key.
At zero, measured tracks stay visible with Apply disabled. The preview shows
the planned shift and a tempo of 100%. It decodes audio to count samples and
check for silence, skipping loudness analysis. Changing the shift reuses
these measurements.

The tool accepts the same audio formats and single-track karaoke ZIPs as
Normalize Audio Gain, plus MP4 and AVI videos with one audio stream. A
two-semitone increase adds ` (Key +2 st)` to the names of
output copies, including the matching audio and CDG inside a ZIP. The tool
checks decoded duration and preserves the CDG packet data. Lossy audio is re-encoded.

Video key changes copy the picture and any compatible subtitle streams at
their original timing. MP4 uses AAC audio. AVI uses MP3 audio and accepts
mono or stereo.

Use [CLI](cli.md#change-audio-key) or [MCP](mcp.md#change-audio-key) to plan
or run key changes without the desktop.

## Change Tempo

Open **Audio Tools → Change Tempo** and select a mix of loose audio and CDG
pairs, single-track karaoke ZIPs, MP4s and AVIs. The desktop preview shows each
track's format, current tempo and duration, target tempo and estimated duration.
Set **Tempo (%)** between 50% and 200% in 0.1% steps. The original speed is
100%. Apply changes the speed of all approved tracks while preserving pitch.

### CDG timing

The **CDG timing** section appears for Audio+G selections. In a mixed batch,
its settings apply only to the loose pairs and karaoke ZIPs. Video rows show
a dash in the CDG timing columns.

**Timing tolerance (ms)** defaults to 20 and applies in both directions from
each graphics command's ideal time at the requested tempo. The preview shows
the maximum speed within that tolerance for each track. **Show timing details**
reveals the largest early and late timing errors at the requested tempo in both
the main preview and **Skipped items**. The option starts unchecked. Changing the tolerance
recalculates the preview. At 100%, you can check capacity before choosing a
tempo change.

By default, the preview blocks tracks that cannot fit within tolerance. Enable
**Allow catch-up** to preview a late-only schedule for those tracks. Set its
**Maximum delay (ms)** separately. It defaults to 100. The schedule must fit
the scaled CDG duration.
Review the timing errors and check the row for each eligible catch-up track you
want to include. The header checkbox selects ready videos and tracks within the timing tolerance.
**Apply Changes** becomes available when at least one eligible track is checked.
The **Skipped items** panel shows timing estimates and reasons for tracks that
cannot be applied. At 100%, the main preview still shows capacity estimates
for tracks it can analyse.

### Export when CDG timing limits are exceeded

Enable **Export as video if needed** in **CDG timing** to render tracks
that cannot meet the selected timing limits. This option starts off.
If catch-up is enabled, the preview tries it first. A track that still
cannot fit shows the video format in its status and the output path on
hover. Clear its row checkbox to exclude it. Other tracks keep their usual
output format. Invalid files and filename conflicts remain blocked.

The renderer scales the original graphics timeline with the audio, preserving
pitch. It uses the saved video conversion settings, including the container,
resolution, frame rate, smoothing and bitrates. For example, a track at 150%
can produce `ABC-001 (Tempo 150%).mp4`. The 50–200% tempo range still applies.
These exports always keep the source pair or ZIP, even with **Delete originals**
selected. Recovery uses the settings approved in the preview.

### Audio+G output names

A tempo of 102% adds ` (Tempo 102%)` to the ZIP name and its audio and CDG
member names, or to both files in
a loose pair. The percentage is relative to the input. The audio keeps its codec
and container when supported for encoding. The timing columns measure CDG packet
placement. A lossy audio codec can add its own encoder delay or padding.
See [Crash recovery](crash-recovery.md) for interrupted desktop runs.

### Video

MP4 and AVI files need one picture stream and one audio stream.
The operation scales the video timeline and preserves musical pitch in the
audio. Lyrics drawn into the picture move with the video. The preview blocks
files with separate subtitles, detected closed captions, chapters, or extra
streams. The **Skipped items** panel shows their available durations and the
reason each video was blocked.

Apply re-encodes the approved videos with names such as
`ABC-001 (Tempo 102%).mp4`. MP4 uses AAC audio. AVI uses MPEG-4 video
and MP3 audio and accepts mono or stereo. Resume interrupted runs from the
[desktop recovery screen](crash-recovery.md).

## Output folders and originals

On desktop, all three Audio Tools save each
adjusted copy beside its own input. Matching loose audio and CDG files stay
together. Use **Browse** in the preview to send all adjusted files to one folder,
or **Use input folders** to return to the default.

All three Audio Tools use **Settings → File processing → Existing output files**.
The default **Ask at end of batch** publishes uncontested tracks first, then
opens one [review](file-workflow-features.md#review-existing-conversion-outputs)
for existing outputs. If either file in a loose pair exists, the decision
applies to both files. The preview blocks tracks that
would write to the same path or replace a selected input.

For key and tempo changes, **Delete originals** starts unchecked and works with either destination, except for CDG-to-video exports. It
removes originals after verification, including any matching loose CDG.
Skipped tracks keep their originals. See [crash recovery](crash-recovery.md)
for interruptions during publication or removal.

CLI and MCP gain and key requests specify an existing output folder and keep the
originals. Use the desktop app for tempo changes.
