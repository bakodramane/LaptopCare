using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace LaptopCare.Desktop.Views;

/// <summary>
/// Makes a short outcome text a polite live region and announces each change.
/// The Text binding must set NotifyOnTargetUpdated=True.
/// </summary>
public static class LiveAnnouncement
{
    public static readonly DependencyProperty IsPoliteProperty = DependencyProperty.RegisterAttached(
        "IsPolite",
        typeof(bool),
        typeof(LiveAnnouncement),
        new PropertyMetadata(false, OnIsPoliteChanged));

    private static readonly DependencyProperty IsPendingProperty = DependencyProperty.RegisterAttached(
        "IsPending",
        typeof(bool),
        typeof(LiveAnnouncement),
        new PropertyMetadata(false));

    /// <summary>Raised for each announcement, whether or not an automation client listens.</summary>
    public static event EventHandler? Announced;

    public static bool GetIsPolite(DependencyObject element) => (bool)element.GetValue(IsPoliteProperty);

    public static void SetIsPolite(DependencyObject element, bool value) => element.SetValue(IsPoliteProperty, value);

    private static void OnIsPoliteChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is TextBlock text && e.NewValue is true)
        {
            AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
            Binding.AddTargetUpdatedHandler(text, OnTargetUpdated);
        }
    }

    private static void OnTargetUpdated(object? sender, DataTransferEventArgs e)
    {
        // The first value of a view being built is not a change.
        if (sender is not TextBlock { IsLoaded: true } text ||
            e.Property != TextBlock.TextProperty ||
            (bool)text.GetValue(IsPendingProperty))
        {
            return;
        }

        // Announce once, after the updates and visibility changes of this turn have settled.
        text.SetValue(IsPendingProperty, true);
        text.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => Announce(text)));
    }

    private static void Announce(TextBlock text)
    {
        text.SetValue(IsPendingProperty, false);
        if (!text.IsVisible || string.IsNullOrEmpty(text.Text))
        {
            return;
        }

        Announced?.Invoke(text, EventArgs.Empty);
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
