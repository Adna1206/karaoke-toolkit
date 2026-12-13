using Avalonia.Automation;
using Avalonia.Controls;
using KaraokeToolkit.App.Shared.Controls;

namespace KaraokeToolkit.Tests.App.Shared;

public class FormFieldTests
{
    [Fact]
    public void ChangingDefinitionRefreshesEditorHelpAndOmitsRepeatedCaptions()
    {
        var definitions = SettingsDefinitions.Instance;
        var field = new ToggleField { Definition = definitions.ValidateBeforeConversion };
        var editor = Assert.IsType<ToggleSwitch>(field.Content);
        Assert.Equal(definitions.ValidateBeforeConversion.ShortDescription, field.Note);
        Assert.Equal(definitions.ValidateBeforeConversion.Description, ToolTip.GetTip(field));

        field.Definition = definitions.RecurseFolders;
        Assert.Null(field.Note);
        Assert.Equal(definitions.RecurseFolders.Label, AutomationProperties.GetName(editor));
        Assert.Equal(definitions.RecurseFolders.Description, AutomationProperties.GetHelpText(editor));
        Assert.Equal(definitions.RecurseFolders.Description, ToolTip.GetTip(field));
    }

    [Fact]
    public void NativeOptionsAndFieldsReflectEachOthersChanges()
    {
        foreach (var field in new BooleanField[] { new ToggleField(), new CheckField() })
        {
            var editor = Assert.IsAssignableFrom<Avalonia.Controls.Primitives.ToggleButton>(field.Content);
            field.IsChecked = true;
            Assert.True(editor.IsChecked);
            editor.SetCurrentValue(Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty, false);
            Assert.False(field.IsChecked);
        }
    }
}
