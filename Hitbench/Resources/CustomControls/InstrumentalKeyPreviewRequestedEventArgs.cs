using System.Windows;

namespace Hitbench.Resources.CustomControls;

public sealed class InstrumentalKeyPreviewRequestedEventArgs(RoutedEvent routedEvent, string key) : RoutedEventArgs(routedEvent)
{
    public string Key { get; } = key;
}
