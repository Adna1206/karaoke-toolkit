using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using KaraokeToolkit.App.Metadata;

namespace KaraokeToolkit.App.Shared.Controls;

/// <summary>One labelled native editor. Value bindings and validation stay on the editor.</summary>
public class FormField : ContentControl
{
    public static readonly StyledProperty<SettingDefinition?> DefinitionProperty =
        AvaloniaProperty.Register<FormField, SettingDefinition?>(nameof(Definition));
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<FormField, string?>(nameof(Label));
    public static readonly StyledProperty<string?> NoteProperty =
        AvaloniaProperty.Register<FormField, string?>(nameof(Note));
    public static readonly StyledProperty<string?> HelpProperty =
        AvaloniaProperty.Register<FormField, string?>(nameof(Help));

    public SettingDefinition? Definition { get => GetValue(DefinitionProperty); set => SetValue(DefinitionProperty, value); }
    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public string? Note { get => GetValue(NoteProperty); set => SetValue(NoteProperty, value); }
    public string? Help { get => GetValue(HelpProperty); set => SetValue(HelpProperty, value); }
    protected override Type StyleKeyOverride => typeof(FormField);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DefinitionProperty)
        {
            Label = Definition?.Label;
            Note = Definition?.ShortDescription == Label ? null : Definition?.ShortDescription;
            Help = Definition?.Description;
        }
        if (change.Property == HelpProperty)
            ToolTip.SetTip(this, Help);

        if (change.Property != ContentProperty && change.Property != LabelProperty &&
            change.Property != HelpProperty && change.Property != NoteProperty)
            return;

        if (Content is not Control editor) return;
        AutomationProperties.SetName(editor, Label);
        AutomationProperties.SetHelpText(editor, Help ?? Note);
        if (editor is CheckBox check && (change.Property == ContentProperty || change.Property == LabelProperty))
            check.Content = new TextBlock { Text = Label, TextWrapping = TextWrapping.Wrap };
    }
}
