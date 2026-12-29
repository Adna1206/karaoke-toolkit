# App structure

App groups related screens and supporting code by feature. Namespaces match
directories, and views share their feature namespace with their view models.

| Folder | Responsibility |
| --- | --- |
| Features/Main | Main window, operation selection, favourites, progress and workflow coordination |
| Features/Settings | Settings window and view model, UI preferences, persistence and window layout |
| Features/Settings/Integrations | Windows Explorer registration, CLI examples and terminal launching, and MCP executable and client configuration |
| Features/About | About window, application credits and bundled licence notice presentation |
| Features/Reports | Session report window and its view model |
| Features/DiscRipping | Disc ripping window and its view model |
| Features/Recipes | Recipe library, builder and per-step settings editor |
| Features/Tagging | Filename-pattern configuration, editable tag preview and tag submission |
| Features/AudioGain | Loudness, peak, fixed gain and key-change previews |
| Features/AudioTempo | Audio+G and video tempo previews, destination and removal options |
| Features/TrackGrouping | Grouping configuration and destination tree preview |
| Features/DiscGrouping | Disc ID parsing options and destination preview |
| Features/AlphabeticalGrouping | File/folder scope selection and alphabetical destination preview |
| Features/Flattening | Flatten depth, approved moves and empty-folder review |
| Features/FilenameRename | Source and destination filename patterns and rename preview |
| Features/ZipRepack | ZIP selection, compression settings and member path preview |
| Metadata | Shared operation and setting definitions |
| Services | Explorer integration, folder launching and Velopack update checks against GitHub Releases |
| Shared | View model base, view locator, window titles and modal dialog presentation |
| Shared/Controls | Form fields, option controls, output folder picker, Refresh button and shared field styles |
| Shared/Previews | Shared preview layouts, selectable destination trees, selection state and background preview work |
| Shared/Processing | Progress screen, operation buttons, pause state, activity log, elapsed time and estimates |
| Assets | Logos, icons and other bundled visuals |

Startup files, global styling, assembly configuration and the application
manifest stay at the project root. Code used by one feature belongs inside that
feature; code used by several features belongs in an appropriate shared folder.
Core continues to own processing and remains independent of App and Avalonia.

`Shared.Previews.OperationPreviewLayout` provides the split workspace for track
grouping, Disc ID grouping, alphabetical grouping, flattening, filename renaming,
ZIP repacking, tagging, and Audio Tools. It owns
the scrolling settings column, preview header, optional resizable issues pane
and footer. Each operation supplies its own controls and submission logic
through `BackRequested` and `ApplyRequested`. Reuse the
[shared button actions](ui-definitions.md#button-icons-and-processing-colours)
in previews and dialogs.
See [shared table styling](ui-definitions.md#activity-and-preview-tables) for preview results.
Views present Core plans and collect approval. Core plans the proposed changes
and validates the approved work when it runs.

Keep each app-owned dialog in its own named file. Standalone XAML dialogs use
the feature's `*Window.axaml` and code-behind pair. Put short, code-built
prompts in the owning feature's `Dialogs/` folder as `*Dialog.cs` files. Keep
the prompt's wording and controls there, and call it from the view that owns
the workflow. Reuse `Shared.PromptDialog` for their common layout. Each
prompt supplies its own footer buttons. Use `ConfirmAsync` for Cancel and
confirm, or `Create` when a prompt needs a different set of actions.
Configure native pickers at the call site through `Shared.ModalDialog`.

Use `Shared.BusyNavigation` for Close and Back from a window with active work.
It checks the owning view model's `IsBusy`, prompts asynchronously, and
waits for the operation to settle before leaving. Supply the existing
cancellation action where the workflow supports it.

`Shared/Typography.axaml` defines the app font, sizes and text roles.
`Shared/Controls/RowSelection.axaml` supplies neutral feedback for navigation,
list and tree rows. See [typography and selection](ui-definitions.md#typography-and-selection).

`Shared/ModalDialog` wraps modal windows and native file/folder pickers. It adds
a translucent smoke layer to the blocked owner's Avalonia overlay layer and
removes it in `finally`, including failed or cancelled opens. The layer tracks
the owner's size and works independently of colour theme or desktop backdrop.
Nested dialogs dim their immediate owner; overlapping dialogs on one owner
share one layer until the last closes. Actual input blocking remains the dialog
or native picker's responsibility. Templates without an overlay layer retain
normal modality without dimming.

OperationPickerView owns the category sidebar, search field, operation list,
descriptions and arrow-key navigation. MainViewModel.Search filters the home
catalogue. Publish the new rows before selecting an operation so the list can
highlight it. MainWindow supplies the source panel and opens the input pickers.
SelectedInputsWindow returns removals only when the user applies the edits.

The main window uses a conventional File / Tools / Help menu, compact branding,
a category sidebar and one operation list. Favourite operations share the same
instances as the normal categories. Selecting a category selects an operation
within it; external input routing and recovery keep navigation synchronized.
On Windows, the main window extends its client area into the title bar and
places the menu beside the app icon and name. The operation picker starts below the
title bar. Avalonia supplies the caption buttons and the remaining space supports
dragging. Other platforms keep the standard menu row and header.
On Windows, secondary windows and dialogs share the transparent caption theme
and inset their content below the Avalonia-drawn title bar.
Add Folders, Add Files and drop actions accumulate sources without replacing the
chosen operation. Clear resets the selection. Source-free operations display
their own instructions. The footer holds status, reports and processing controls.
The selected category lasts for the current session.

Tools also opens the Recipe Builder. Core's `Recipes` folder owns the portable
workflow definitions, chaining constraints and execution; App coordinates runs
through the existing main progress/report screen. See [recipes.md](../user/recipes.md).
The builder edits saved recipes only. Its library populates the home Recipes
category and Favourites; input controls follow the selected recipe's first step.

`Shared/Processing` provides the reusable progress UI. Each host creates its
own `OperationProgress` with a callback for status messages. Bind that object
to `OperationProgressView` and the `Progress` property of `OperationButtons`.
The host supplies the Start command. The shared component handles Pause,
Resume and Stop, including withdrawing a pending pause.
`RunActivity` holds rows, counts, timing and estimates. `ActivityLogView`
attaches auto-scroll while loaded.

`MainViewModel.RunProgress` serves conversions, retries, recovery, validation,
file operations, Audio Tools, tagging and recipes. Its `ProcessingRun` owns
cancellation, the pause request, active clock and UI-dispatched progress.
Stop progress before presenting results and end the run before returning to
idle so queued callbacks cannot overwrite the report or a later run. The
host owns outcomes, `ResultsWindow`, retry scopes and recovery discovery.
Tagging configuration, disc ripping and quarantine restoration retain their
separate modal busy-state handling.

Core's `Recovery/OperationFolderAccess` reserves input folders before
preview or execution and adds approved destinations before writing.
Keep the lease alive through pauses, conflict review and the last file change.
Release the reservation before offering recovery. The recovery chooser lists
independent jobs, rechecks the selection and acquires the saved folder scope.
`Shared/OperationFolderDialogs` presents warnings for disc capture and
quarantine moves inside their own dialogs.
See [multiple windows](../user/crash-recovery.md#multiple-windows).

The view locator resolves a feature's `*ViewModel` to its `*Window` in the same
namespace. Window creation and operation execution use explicit routes. Test folders
follow the corresponding Core responsibility or App feature; shared fixtures and
opt-in benchmarks have their own folders in `KaraokeToolkit.Tests`.
