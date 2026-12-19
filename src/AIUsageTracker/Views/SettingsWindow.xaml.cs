using System.Windows;
using AIUsageTracker.Services;
using AIUsageTracker.ViewModels;

namespace AIUsageTracker.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow(SettingsService settingsService, System.Action? testNotificationAction = null, System.Action? refreshed = null)
    {
        InitializeComponent();
        DataContext = new SettingsViewModel(settingsService, Close, testNotificationAction, refreshed);
    }
}
