# Desktop UI guidelines

## Dialog design

Use modal dialogs for decisions that block the current task, important
acknowledgements, and explicit requests to open a tool or reference window.
Show routine feedback in the status bar or beside the relevant control.

- Start with a visible heading that names the task, decision, or outcome. Use
  `heading2` for short prompts and `heading1` for larger tool windows.
- Keep the body focused on what the user needs to decide or do. Summarize the
  immediate consequence and put long file lists in a bounded scrolling area.
  Use labelled sections, tabs, or field help for larger forms.
- Use a shared footer. Place dismissal to the left of the primary action
  and give each action a label that describes the result. Use a single Close
  or acknowledgement button for simple prompts. About uses the shared OK
  action. Tool windows such as Last Run Report, Disc Ripping and Recipe
  Builder rely on the title bar and Escape for closing.
- Enable confirmation when the required choice or input is ready. Focus the
  safe action when a confirmation opens and use the shared red
  `destructive` style for actions that discard, delete, or overwrite.

Design reference. [Povio, Dos and Don'ts of Product Design: Dialogs](https://povio.com/blog/product-design-dialogs)

## Shared presentation

Use App's shared `WindowSpacing` values for the 24-DIP horizontal and 14-DIP
vertical inset in dialogs and the main footer, and the 10-DIP gap between
footer buttons.
Use the shared `windowFooter` border style for the divider above bottom
actions. Add the `dialog` class when the footer sits inside an inset dialog
grid. Ordinary labels and controls inherit Fluent typography. Use the shared
heading, small-text, caption and code styles for their respective roles.
Use `Shared.StatusBar` for footer messages with an icon. Bind `Message` and
`Kind` to the current text and severity. Info is neutral. Processing and
Success share a green surface with a play symbol and check mark respectively.
Paused uses an amber surface with a pause icon for pending and acknowledged
pauses. Warning uses a triangle and Failure a red cross. Messages that exceed the available width
scroll horizontally, pausing at each end. New messages start at the beginning.
Put footer status and progress inside the footer divider. Place the progress
bar to the right of its message using the shared `StatusProgressGap` and
`StatusProgressWidth`.
Use one status bar per window. Publish new feedback into its current message
and severity instead of adding another bar.

Use a 16-DIP monochrome icon beside the label on main menu commands. Reuse
the same geometry at 22 DIP next to the corresponding window heading.
Use an icon badge for short message and confirmation dialogs, with warning
color for destructive confirmations. Menu categories and settings pages use
text labels.

Open app dialogs through `ModalDialog.ShowAsync` so Escape dismisses them
after focused controls have had a chance to handle the key. Escape uses the
normal window close path, including any close guards.
Use `Shared.PromptDialog` for short app-owned prompts. Native pickers use the
platform's layout and a task-specific title.

## Button icons and processing colours

Set the content of a native button to a [shared action](../../KaraokeToolkit.App/Shared/ButtonAction.cs),
for example `Content="{x:Static shared:ButtonAction.Back}"` in XAML
or `Content = ButtonAction.Cancel` in C#. The application template renders
the icon and label together. The shared `PathIcon` style centres icons vertically
and keeps fractional offsets so wide glyphs stay centred at small sizes. The label supplies the accessible name unless
the view gives a more specific one. Bind the whole action when it changes,
as with Pause and Resume. Keep commands, click handlers and keyboard
behaviour on the button. Text alone works for choices such as **Later**
and **Skip all**.

Use the [shared Refresh button](../../KaraokeToolkit.App/Shared/Controls/RefreshButton.cs)
in preview headers and the disc drive picker. For example, use
`<ui:RefreshButton Command="{Binding RefreshCommand}"/>` with the
`Shared.Controls` namespace. Each view supplies its own command or click
handler and controls when the button is enabled.

| Action | Icon | Meaning |
| --- | --- | --- |
| Back | Left arrow | Return to the operation list through the usual navigation checks |
| Refresh | Two circular arrows | Reload the preview or scan for drives |
| Retry Failed | Single circular arrow | Run failed items again |
| Cancel | Cross | Dismiss pending edits or cancel a scan or download |
| Close | Window with a cross | Close this window |
| Start and Resume | Play | Start the selected workflow or continue it |
| Pause | Two bars | Request a pause at the next safe point |
| Stop | Square | End the run and keep completed changes, including during overwrite review |

Use `Shared.Processing.OperationButtons` with the shared progress view.
Follow the [Windows progress guidelines](https://learn.microsoft.com/en-us/windows/win32/uxguide/progress-bars)
when choosing Stop or Cancel. Explain what stopping preserves in the tooltip.
Use the `processing` class for progress bars and buttons that start or
resume work. The green palette follows the light or dark theme. Use neutral
buttons for Back, Cancel, Refresh, Pause and Stop so the action that starts
or resumes processing stands out. Use red for destructive confirmations and
the chosen accent for ordinary selections. Show Resume immediately on a pause request.
Both main bars turn amber only after the worker pauses. They return to
green on resume and use neutral fills for stopped, warning or failed runs.

## Shared form fields

Use `KaraokeToolkit.App.Shared.Controls` for settings, recipe steps and preview
forms. The field owns spacing, wrapping, help and the editor's accessible name.
Bind visibility to the field so its caption and note disappear with the editor.

```xml
<ui:ToggleField Definition="{Binding Definitions.ValidateBeforeConversion}"
                IsChecked="{Binding ValidateBeforeConversion}"/>
<ui:CheckField Label="Include subfolders" IsChecked="{Binding IncludeSubfolders}"/>
<ui:FormField Classes="preference" Definition="{Binding Definitions.Theme}">
    <ComboBox ItemsSource="{Binding Themes}" SelectedIndex="{Binding Theme}"/>
</ui:FormField>
```

- Use `ToggleField` for preferences and `CheckField` for operation options.
  Both bind `IsChecked` two ways. Keep selection and mixed states in table controls.
- Supply a `Definition` for catalogue wording. Its short description appears
  below the label or editor when distinct from the label. Its full description
  supplies hover and accessibility help. For local wording use `Label`, optional
  `Note` and optional `Help` together instead.
- Put native choices, numeric inputs and text editors in `FormField`. Keep
  typed bindings, ranges, validation and editable choice templates on the editor.
  Name each input separately in a composite field. The `preference` class
  sizes desktop settings editors. Preview editors fill the available width.
- Use `OutputFolderField` for the browse and reset actions in gain and tempo
  previews. The host handles folder selection and changes to the destination.
- Edit `Shared/Controls/Fields.axaml` for shared templates and spacing. Use
  `TextBlock.fieldNote` for standalone field guidance and `heading3` for sections.

## Settings pages and preview sections

Reuse `Shared/Controls/Sidebar.axaml` by setting `Classes="sidebar"` and
`TabStripPlacement="Left"` on a `TabControl`. Settings adds the `preferences`
class for its field cards. Use text headers for the direct `TabItem` children.
Each header doubles as the page title. Set `Tag` on the first page of each
group to show the group label. After the first page, a group label includes
a theme-aware divider with 12 logical pixels of space above and below.
The headings add no keyboard stops. Keep the direct-child selectors so nested
controls such as the accent picker retain their own tab templates. Give each
page its own vertical scroll viewer to keep the sidebar and title available.

| Group | Pages |
| --- | --- |
| Application | General (Appearance and Updates) |
| Processing | File processing, Output naming, Audio, Video, ZIP archives, CD+G ripping |
| System | Recovery, Integrations (Windows Explorer where available, CLI and MCP) |

Use the shared styles in `Shared/Controls/Fields.axaml` for related fields.
Settings pages give each section a padded border. Preview columns use the
same headings and tighter spacing. The preview layout already provides scrolling.

```xml
<StackPanel Classes="settingsPanel">
    <HeaderedContentControl Classes="settingsSection" Header="Parent folders"
                            IsVisible="{Binding UsesTrailingDigits}">
        <StackPanel>
            <ui:CheckField Label="Create parent folders" IsChecked="{Binding CreateParents}"/>
        </StackPanel>
    </HeaderedContentControl>
</StackPanel>
```

Use short sentence-case headings. Group preview fields by input, operation
and output where applicable. A simple operation can use one section. Bind
visibility to the section when all its fields are conditional. Keep overwrite,
move and deletion choices visible. Reserve expanders for optional details
such as command examples or client configuration.

## Operation and setting definitions

`KaraokeToolkit.App/Metadata` contains immutable presentation definitions. These
belong to App because they describe the user interface; Core owns execution,
format support and validation.

- `OperationDefinitions.cs`: operation IDs, names, short and full descriptions,
  categories, availability, input selection scope and routing information. The
  same definitions serve the normal sections and Favourites.
- `SettingsDefinitions.cs`: setting IDs, labels, concise notes, full hover help,
  categories and displayed choices. The Options layout binds to these definitions
  through `SettingsViewModel.Definitions`; it remains hand-authored XAML.

Desktop input definitions distinguish a batch of files and folders, a batch of
folders, a single disc, and a single quarantine manifest. Batch operations accept
one or more sources through the home screen. Ripping and restoration select their
single input after Start. Saved recipes use the first step's input rules.
Conversion pickers and the conversion planner share the accepted file extensions.
The home screen checks these extensions and path types before enabling Start.

Built-in definitions take Core's `OperationId` and derive their existing saved
string IDs through the shared catalogue. Presentation labels remain in App;
dynamic saved recipes keep `Recipe:<GUID>` IDs. See [operation contracts](operations.md)
for capabilities, general/conversion requests and explicit CLI exposure decisions.

`ActionChoice` adds per-user favourite state to a shared operation definition.
Favourites are saved separately by stable ID. The home category sidebar keeps
its selection for the current session. Each category has a shared definition
that supplies its display label. Operations and navigation use that same definition.
Renaming a label does not change a saved favourite. Keep IDs stable when editing
definitions, and do not add user state to the catalogues.

The settings dialog remembers its last-used page only for the lifetime of the main
window. Its normal size is saved in logical pixels across restarts, including when
the dialog is cancelled. This saves only presentation state and already-applied
preferences. On opening, the size and position are constrained to the owner's
screen working area, accounting for display scaling. Invalid saved dimensions
fall back to the default size; maximized/minimized dimensions are not remembered.

Defaults remain in the typed `ConversionOptions`, `AudioBitratePreferences` and
settings-store fallbacks. Presentation defaults and persistence live in
`KaraokeToolkit.App/Features/Settings`; processing defaults and persistence remain in Core.
The App store adds its XML entries inside Core's atomic save transaction, retaining
compatibility with existing settings files. The catalogues do not introduce
another copy of defaults.
Colour theme (System/Light/Dark), accent colour (System/Custom) and window
backdrop (Automatic/Solid/Mica/Acrylic) are independent desktop preferences.
Under **Settings → General → Appearance**, choose **Custom** and open the
colour swatch to preview a new accent in both light and dark themes.
Apply or OK saves it. Cancel or closing the window restores the last applied
accent. Reset selects System for the accent. Processing, pause and error
colours remain independent of the accent.
On Windows 11, Automatic tries Mica, then Acrylic, then Solid. Automatic uses
Solid elsewhere. Acrylic uses Dark with the System theme preference, and an
explicit Light choice overrides it. Other materials use the saved theme.
Explicit effects fall back to
Solid when unavailable; other platforms currently use Solid. All open and newly
opened windows use the applied preference, including dialogs. The actual OS
transparency level controls whether the background is transparent, with a themed
opaque fallback for suppressed effects. Reset stages System and Automatic.
Core validators remain authoritative; tests verify that displayed choices include
the defaults and are accepted by those validators. Input metadata controls the
source picker scope, not the detailed format validation performed by Core.

## Activity and preview tables

Use `Shared.TableView` for the activity log and operation preview tables. It
provides the frame, header styling and row dividers. Header labels are
vertically centred, including when another label wraps. Each view defines the
column layout and keeps its own list or tree behavior.

Bind `TableView.Selection` for tables that approve work. The shared header
checkbox toggles all ready rows and shows a mixed state for partial selections.
Bind each row to its `PreviewChoice`. Use the same choice for files that publish
together, and filter unapproved work when creating the operation submission.
The issues table uses the plain table style and shows the reason for each row.
Use `Shared.Previews.DestinationPreviewTable` for hierarchical destinations. Its folder
checkboxes select entire branches, and its leaf rows show full paths on hover.
Set `ShowSourceColumn` for a source tree with a separate destination column.

For scans that can take time, use the read-only **Scan details** table in
`OperationPreviewLayout`. The `PreviewWork.ReadAsync` callback receives a
`PreviewRows` instance tied to its input scan. Append source details in scan
order from the worker. Edits can reuse these rows. For setting-dependent
proposals, check cancellation after awaiting the scan and call
`PreviewProgress.StartRows()` on the UI thread before starting the planner.
The first batch is posted immediately. Subsequent batches use the same
100 ms interval as progress updates. Finish the current request with
`PreviewProgress.Finish()` to discard pending rows and show the final plan.
Keep approval choices and conflict decisions in the final preview.

Follow the [activity table message standard](activity-messages.md). Activity
rows use structured `ConversionProgress` source and label fields.
Use `Processing` for per-item progress. The desktop formats paths relative
to the displayed source root where possible. Mark progress-only updates
with `ShowInActivity = false` to update the bars without filling the table
with repeated counts. Use `Skipped` and `Failed` with a reason for issues.

The shared preview footer supplies Back and the confirmation button.
Bind `CanApply` to enable confirmation and supply `ApplyAction` when the
default **Apply Changes** needs a more specific label. Group by Track ID
switches between **Move items** and **Copy items** with the same readiness cue.

## Adding operations and settings

To add an operation, define its metadata and implement its execution route, then
extend the relevant workflow tests. To change setting wording, edit its catalogue
entry; labels, notes and hover descriptions will use that entry everywhere they
are bound. New settings still need typed values, persistence and validation.

The Recipe Builder reuses these operation labels and setting definitions. Core's
`RecipeOperations` supplies execution and chaining constraints by the same stable
operation IDs. Register recipe support there only when an operation has a
non-interactive input/output contract; catalog tests check the builder's supported
IDs. See [recipes.md](../user/recipes.md) for settings snapshots and output flow.
