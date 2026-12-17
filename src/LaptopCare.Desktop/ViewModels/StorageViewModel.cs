using LaptopCare.Application.Services;
using LaptopCare.Core.Actions;

namespace LaptopCare.Desktop.ViewModels;

public sealed class StorageViewModel : PageViewModel
{
    private readonly List<ActionItemViewModel> _actions;

    public StorageViewModel(
        LocalizationService localization,
        MaintenanceActionService service,
        Action onActionCompleted)
        : base(localization)
    {
        _actions = ActionCatalog.ForCategory(MaintenanceCategory.Storage)
            .Select(action => new ActionItemViewModel(action.Id, service, localization, _ => onActionCompleted()))
            .ToList();
    }

    public override string NavTitleKey => "Nav.Storage";

    public IReadOnlyList<ActionItemViewModel> Actions => _actions;

    public override void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        foreach (var item in _actions)
        {
            item.Dispose();
        }

        base.Dispose();
    }
}
