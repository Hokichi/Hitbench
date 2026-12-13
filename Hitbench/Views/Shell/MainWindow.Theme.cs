using Hitbench.Services.Ui;
using Hitbench.Views.Pages;
using System.Windows;

namespace Hitbench;

public partial class MainWindow
{
    public OHsThemeService ThemeService { get; private set; } = null!;
    public Task ThemeChangeCompletion { get; private set; } = Task.CompletedTask;
    private void OnThemeToggle(object sender, RoutedEventArgs e) => ThemeChangeCompletion = ChangeThemeAsync();
    private async Task ChangeThemeAsync()
    {
        var fromWorkstation = PageHost.Content is WorkstationPage;
        try { await ThemeService.ChangeThemeAsync(ThemeService.IsLightTheme ? 0 : 1, lifetime.Token); }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception error) { ReportContextError(fromWorkstation, "Unable to change theme", error); }
    }
}
