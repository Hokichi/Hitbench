using Hitbench.Core.Entities;
using System.Windows;

namespace Hitbench.Resources.CustomControls;

public sealed class SampleSelectionRequestedEventArgs(RoutedEvent routedEvent, Sample sample) : RoutedEventArgs(routedEvent)
{
    public Sample Sample { get; } = sample;
}