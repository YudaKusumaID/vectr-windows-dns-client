using System.Diagnostics;
using Microsoft.Toolkit.Uwp.Notifications;

namespace Vectr.Services;

/// <summary>
/// Windows toast notification service.
/// </summary>
public class NotificationService
{
    private readonly Configuration.ConfigManager _configManager;

    public NotificationService(Configuration.ConfigManager configManager)
    {
        _configManager = configManager;
    }

    /// <summary>
    /// Show notification when protection is enabled.
    /// </summary>
    public void ShowProtectionEnabled()
    {
        if (!_configManager.Config.Options.ShowNotifications) return;

        try
        {
            new ToastContentBuilder()
                .AddText("DNS Protection Enabled")
                .AddText("Your DNS queries are now secured with DoQ")
                .SetToastDuration(ToastDuration.Short)
                .Show();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Notification error: {ex.Message}");
        }
    }

    /// <summary>
    /// Show notification when protection is disabled.
    /// </summary>
    public void ShowProtectionDisabled()
    {
        if (!_configManager.Config.Options.ShowNotifications) return;

        try
        {
            new ToastContentBuilder()
                .AddText("DNS Protection Disabled")
                .AddText("Standard DNS is now being used")
                .SetToastDuration(ToastDuration.Short)
                .Show();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Notification error: {ex.Message}");
        }
    }

    /// <summary>
    /// Show notification when connection fails.
    /// </summary>
    public void ShowConnectionError(string message)
    {
        if (!_configManager.Config.Options.ShowNotifications) return;

        try
        {
            new ToastContentBuilder()
                .AddText("Connection Error")
                .AddText(message)
                .SetToastDuration(ToastDuration.Long)
                .Show();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Notification error: {ex.Message}");
        }
    }

    /// <summary>
    /// Show notification when reconnecting.
    /// </summary>
    public void ShowReconnecting()
    {
        if (!_configManager.Config.Options.ShowNotifications) return;

        try
        {
            new ToastContentBuilder()
                .AddText("Reconnecting...")
                .AddText("Attempting to restore DoQ connection")
                .SetToastDuration(ToastDuration.Short)
                .Show();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Notification error: {ex.Message}");
        }
    }
}
