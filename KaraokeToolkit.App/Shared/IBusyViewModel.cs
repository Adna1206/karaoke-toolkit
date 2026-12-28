using System.ComponentModel;
using KaraokeToolkit.App.Shared.Processing;

namespace KaraokeToolkit.App.Shared;

internal interface IBusyViewModel : INotifyPropertyChanged
{
    bool IsBusy { get; }
    OperationProgress? RunProgress => null;
}
