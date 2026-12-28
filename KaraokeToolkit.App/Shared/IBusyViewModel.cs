using System.ComponentModel;
using KaraokeToolkit.App.Shared.Processing;

namespace KaraokeToolkit.App.Shared;

internal interface IBusyViewModel : INotifyPropertyChanged
{
    bool IsBusy { get; }
    OperationProgress? RunProgress => null;
    ButtonAction InterruptAction => RunProgress?.IsActive == true ? ButtonAction.Stop : ButtonAction.Cancel;
}
