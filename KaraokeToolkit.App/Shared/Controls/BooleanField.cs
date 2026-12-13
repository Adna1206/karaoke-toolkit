using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;

namespace KaraokeToolkit.App.Shared.Controls;

/// <summary>Two-state form options. Table selections retain their own tri-state controls.</summary>
public abstract class BooleanField : FormField
{
    public static readonly DirectProperty<BooleanField, bool> IsCheckedProperty =
        AvaloniaProperty.RegisterDirect<BooleanField, bool>(nameof(IsChecked),
            field => field.IsChecked, (field, value) => field.IsChecked = value,
            defaultBindingMode: BindingMode.TwoWay);

    private readonly ToggleButton editor;

    public bool IsChecked
    {
        get => editor.IsChecked == true;
        set => editor.IsChecked = value;
    }

    protected BooleanField(ToggleButton editor)
    {
        this.editor = editor;
        editor.PropertyChanged += (_, change) =>
        {
            if (change.Property == ToggleButton.IsCheckedProperty)
                RaisePropertyChanged(IsCheckedProperty, change.OldValue is true, IsChecked);
        };
        Content = editor;
    }
}

public sealed class ToggleField : BooleanField
{
    public ToggleField() : base(new ToggleSwitch()) => PseudoClasses.Set(":switch", true);
}

public sealed class CheckField : BooleanField
{
    public CheckField() : base(new CheckBox()) => PseudoClasses.Set(":check", true);
}
