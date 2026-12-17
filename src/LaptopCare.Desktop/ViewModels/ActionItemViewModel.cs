using System.Windows.Input;
using LaptopCare.Application.Models;
using LaptopCare.Application.Services;
using LaptopCare.Core.Activity;
using LaptopCare.Core.Actions;
using LaptopCare.Core.Diagnostics;

namespace LaptopCare.Desktop.ViewModels;

/// <summary>
/// One maintenance action button with its short explanation and result banner.
/// Results describe the Windows handoff only.
/// </summary>
public sealed class ActionItemViewModel : ObservableObject, IDisposable
{
    private readonly MaintenanceActionService _service;
    private readonly LocalizationService _localization;
    private readonly Action<ActionInvocationResult>? _onCompleted;
    private bool _isBusy;
    private bool _hasResult;
    private ActivityOutcome _outcome;
    private ErrorCategory _errorCategory = ErrorCategory.None;

    public ActionItemViewModel(
        MaintenanceActionId actionId,
        MaintenanceActionService service,
        LocalizationService localization,
        Action<ActionInvocationResult>? onCompleted = null)
    {
        ActionId = actionId;
        _service = service;
        _localization = localization;
        _onCompleted = onCompleted;
        ExecuteCommand = new AsyncRelayCommand(ExecuteAsync);
        _localization.Changed += OnLocalizationChanged;
    }

    public MaintenanceActionId ActionId { get; }

    public ICommand ExecuteCommand { get; }

    public string Title => _localization.Current.ActionTitle(ActionId);

    public string Description => _localization.Current.ActionDescription(ActionId);

    public string ButtonText => _localization.Current.ActionButton(ActionId);

    public string StepsText => _localization.Current.ActionSteps(ActionId);

    public string ManualStepsHeading => _localization.Current.Get("Action.ManualStepsHeading");

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public bool HasResult
    {
        get => _hasResult;
        private set => SetProperty(ref _hasResult, value);
    }

    public bool IsFailure => _hasResult && _outcome is not (ActivityOutcome.OpenedSettings or ActivityOutcome.OpenedTool or ActivityOutcome.OpenedFolder);

    public string ResultMessage =>
        !_hasResult
            ? string.Empty
            : IsFailure
                ? $"{_localization.Current.OutcomeText(_outcome)} — {_localization.Current.ErrorText(_errorCategory)}"
                : _localization.Current.OutcomeText(_outcome);

    private async Task ExecuteAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        HasResult = false;
        try
        {
            var result = await _service.InvokeAsync(ActionId);
            _outcome = result.Outcome;
            _errorCategory = result.Launch.ErrorCategory;
            HasResult = true;
            OnPropertyChanged(nameof(IsFailure));
            OnPropertyChanged(nameof(ResultMessage));
            _onCompleted?.Invoke(result);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnLocalizationChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(StepsText));
        OnPropertyChanged(nameof(ManualStepsHeading));
        OnPropertyChanged(nameof(ResultMessage));
    }

    public void Dispose()
    {
        _localization.Changed -= OnLocalizationChanged;
        GC.SuppressFinalize(this);
    }
}
