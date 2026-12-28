using System.Windows.Input;

namespace LaptopCare.Desktop.ViewModels;

public sealed class RelayCommand : ICommand
{
    private readonly Action _execute;
    private readonly Func<bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => _canExecute?.Invoke() ?? true;

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            _execute();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Runs one asynchronous operation at a time. The wrapped method should handle its own errors.
/// Anything that still escapes is reported through <c>setUnexpectedFailure</c> without details;
/// the same callback is reset when the command next starts. Cancellation is not a failure.
/// </summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly Func<bool>? _canExecute;
    private readonly Action<bool>? _setUnexpectedFailure;
    private bool _isRunning;

    public AsyncRelayCommand(
        Func<Task> execute,
        Func<bool>? canExecute = null,
        Action<bool>? setUnexpectedFailure = null)
    {
        _execute = execute;
        _canExecute = canExecute;
        _setUnexpectedFailure = setUnexpectedFailure;
    }

    public event EventHandler? CanExecuteChanged;

    public bool IsRunning => _isRunning;

    public bool CanExecute(object? parameter) => !_isRunning && (_canExecute?.Invoke() ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter))
        {
            return;
        }

        _isRunning = true;
        RaiseCanExecuteChanged();
        try
        {
            _setUnexpectedFailure?.Invoke(false);
            await _execute();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // The exception is deliberately not shown or recorded.
            _setUnexpectedFailure?.Invoke(true);
        }
        finally
        {
            _isRunning = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
