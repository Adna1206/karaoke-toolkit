# Group by Track ID

In **Organization**, select files or folders and open **Group by Track
ID**. Choose whether to scan folders for files, with optional recursion, or
group each selected folder as a whole. Whole folders keep their contents and
names. Files keep their names and matching audio and graphics are grouped together.
The preview lists files without a recognizable track ID under skipped items.
The preview scans on open and when you select **Refresh**. Grouping options
update the tree from the scanned files and folders after a short pause. You can
keep editing while the previous tree is visible. The selected **Move items** or
**Copy items** action becomes available when the latest plan is ready. If
whole-folder mode uses a different destination, **Refresh** checks it for conflicts
before you can apply the plan. The status bar shows counts and percentages when a
stage has a known total.
The preview opens in the main workspace. **Back** returns to the selected
operation and inputs, with confirmation if you changed the grouping settings.
After you select **Move** or **Copy**, the footer shows an animated bar while
the app prepares recovery for the approved items. Once item processing
begins, the item and total progress bars show completion percentages.

An ID can have letters directly after the digits. `ABC-369A` and `ABC-369B`
group with `ABC-369` by number and keep their full names.

- **Number ranges** uses a configurable range size and origin. With 50 starting
  at 1, `ABC33601` and `ABC-33650` go in `ABC-33601 to ABC-33650` when the
  range separator is set to **to**. `ABC-33600` goes in the preceding range.
- **Trailing digits** can name the same interval with `x`, `X`, `#`, or the
  range start followed by `s`. Optional automatic parents add one masked digit
  at each level. You can limit parent depth and skip single-child parents.
- Whole-folder mode understands names such as `ABC-31xxx` and
  `ABC-31000 to ABC-31999`. The full interval must fit inside the destination
  group. Range-start labels such as `ABC-31000s` are ambiguous as inputs.
  Distinct prefixes remain independent.

**Minimum ID digits** controls leading zeroes in generated group names. Leave it
at `0` to use the source width. Choose `1` to `9` to set a minimum width. With
five digits, the interval 300–399 can appear as `ABC-003xx` or
`ABC-00300 to ABC-00399`. Larger numbers keep all their digits. The setting
applies to automatic parents and to groups that contain whole folders.
It preserves source names and uses the numeric IDs to determine group membership
and parent depth. Added zeroes do not create extra parent levels.

With **Group files inside folders**, select several folders to group the tracks
inside each one. For example, selecting `ABC-20xxx` and `ABC-29xxx` creates
the new groups under their respective selected folders. **Include subfolders**
extends the scan while keeping those same destinations. If you select a folder
and one of its subfolders, tracks in the subfolder belong to that more specific
selection. Grouping reuses matching levels in the selected folder's path. The
preview lists sibling destinations together and adds separate branches when
destinations have different parents. Items already at their planned path are skipped.

With **Include subfolders** and **Move**, grouping removes empty subfolders
along the original paths of successfully moved files, starting with the deepest
folder. It keeps selected folders, unrelated empty folders and any folder that
still contains files or subfolders. Copy leaves the source folders in place.

For individual files and whole-folder items with a common containing folder,
the desktop uses that folder. For folders from different locations, switch to
**Group selected folders as items** and use **Choose destination…** in the
preview. Individual files from different locations use the destination picker
before the preview opens.

Review the live destination tree before applying. Use **Expand all** and
**Collapse all** beside **Refresh** to open or close every branch.
Use a destination folder's checkbox to check or clear every item inside it,
including items in collapsed subfolders. A dash means only some items are
checked. Use the header checkbox for the whole tree or a file's checkbox for
an individual item. Related audio and CDG files stay selected together.
When there are skipped items or conflicts, drag the divider above their panel
to resize it. Drag it to the bottom to hide the panel and back up to reopen it.
The desktop skips a whole track or folder if its destination is occupied,
including both members of an audio/CDG pair. Other groups can proceed.
The General **Replace** setting never replaces a destination folder.
Resolve structural conflicts such as overlapping folders before applying. Applying uses the
approved list. A missing source or newly occupied destination skips the affected
group, and new files enter the list when you refresh. The desktop preview
defaults to Move, which requires a same-volume
destination. CLI and MCP default to Copy.
Interrupted publication can be resumed from the saved plan using Recover.
The same operation is available through the [CLI](cli.md) and [MCP](mcp.md).
