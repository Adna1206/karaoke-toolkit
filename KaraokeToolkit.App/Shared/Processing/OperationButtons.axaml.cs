using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace KaraokeToolkit.App.Shared.Processing;

/// <summary>The host supplies Start. The attached progress model owns Pause, Resume and Stop.</summary>
public partial class OperationButtons : UserControl
{
    public static readonly StyledProperty<OperationProgress?> ProgressProperty =
        AvaloniaProperty.Register<OperationButtons, OperationProgress?>(nameof(Progress));
    public static readonly StyledProperty<ICommand?> StartCommandProperty =
        AvaloniaProperty.Register<OperationButtons, ICommand?>(nameof(StartCommand));

    public OperationProgress? Progress { get => GetValue(ProgressProperty); set => SetValue(ProgressProperty, value); }
    public ICommand? StartCommand { get => GetValue(StartCommandProperty); set => SetValue(StartCommandProperty, value); }

    public OperationButtons() => InitializeComponent();
}
