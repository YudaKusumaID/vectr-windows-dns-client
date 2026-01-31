using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using Vectr.Configuration;

namespace Vectr.Services;

/// <summary>
/// Manages the system tray icon and context menu.
/// </summary>
public class TrayIconManager : IDisposable
{
    private readonly ConfigManager _configManager;
    private TaskbarIcon? _trayIcon;
    private bool _disposed;

    public TrayIconManager(ConfigManager configManager)
    {
        _configManager = configManager;
    }

    /// <summary>
    /// Current connection state for icon display.
    /// </summary>
    public ConnectionStatus Status { get; private set; } = ConnectionStatus.Disconnected;

    /// <summary>
    /// Event raised when status changes.
    /// </summary>
    public event EventHandler<ConnectionStatus>? StatusChanged;

    /// <summary>
    /// Initialize the tray icon.
    /// </summary>
    public void Initialize()
    {
        _trayIcon = new TaskbarIcon
        {
            ToolTipText = "Vectr - DNS over QUIC",
            ContextMenu = CreateContextMenu()
        };

        UpdateIcon();
    }

    /// <summary>
    /// Update the connection status and icon.
    /// </summary>
    public void SetStatus(ConnectionStatus status)
    {
        Status = status;
        UpdateIcon();
        StatusChanged?.Invoke(this, status);
    }

    private void UpdateIcon()
    {
        if (_trayIcon == null) return;

        var (iconColor, tooltip) = Status switch
        {
            ConnectionStatus.Connected => ("Green", "Vectr: Protected (DoQ Active)"),
            ConnectionStatus.Connecting => ("Yellow", "Vectr: Connecting..."),
            ConnectionStatus.Error => ("Red", "Vectr: Connection Failed"),
            _ => ("Gray", "Vectr: Protection Disabled")
        };

        _trayIcon.ToolTipText = tooltip;

        _trayIcon.Icon = CreatePlaceholderIcon(iconColor);
    }

    private ContextMenu CreateContextMenu()
    {
        var menu = new ContextMenu();

        // Status header (non-clickable)
        var statusItem = new MenuItem
        {
            Header = GetStatusText(),
            IsEnabled = false,
            FontWeight = FontWeights.Bold
        };
        menu.Items.Add(statusItem);

        // Server info
        var serverItem = new MenuItem
        {
            Header = $"Server: {GetServerDisplayName()}",
            IsEnabled = false
        };
        menu.Items.Add(serverItem);

        menu.Items.Add(new Separator());

        // Protection toggle
        var protectionItem = new MenuItem
        {
            Header = _configManager.Config.State.Enabled ? "✓ Protection Enabled" : "Protection Disabled",
            IsCheckable = false
        };
        protectionItem.Click += (_, _) => ToggleProtection();
        menu.Items.Add(protectionItem);

        menu.Items.Add(new Separator());

        // Settings
        var settingsItem = new MenuItem { Header = "Settings..." };
        settingsItem.Click += (_, _) => OpenSettings();
        menu.Items.Add(settingsItem);

        // Test Connection
        var testItem = new MenuItem { Header = "Test Connection" };
        testItem.Click += async (_, _) => await TestConnectionAsync();
        menu.Items.Add(testItem);

        menu.Items.Add(new Separator());

        // Exit
        var exitItem = new MenuItem { Header = "Exit" };
        exitItem.Click += (_, _) => App.ExitApplication();
        menu.Items.Add(exitItem);

        // Refresh menu on open
        menu.Opened += (_, _) => RefreshMenu(menu);

        return menu;
    }

    private void RefreshMenu(ContextMenu menu)
    {
        // Update status and server info when menu opens
        if (menu.Items[0] is MenuItem statusItem)
        {
            statusItem.Header = GetStatusText();
        }
        if (menu.Items[1] is MenuItem serverItem)
        {
            serverItem.Header = $"Server: {GetServerDisplayName()}";
        }
        if (menu.Items[3] is MenuItem protectionItem)
        {
            protectionItem.Header = _configManager.Config.State.Enabled
                ? "✓ Protection Enabled"
                : "Protection Disabled";
        }
    }

    private string GetStatusText()
    {
        return Status switch
        {
            ConnectionStatus.Connected => "Status: DoQ Active",
            ConnectionStatus.Connecting => "Status: Connecting...",
            ConnectionStatus.Error => "Status: Connection Failed",
            _ => "Status: Disabled"
        };
    }

    private string GetServerDisplayName()
    {
        if (_configManager.Config.Server.Type == "custom")
        {
            var customServer = _configManager.Config.Server.CustomServers
                .FirstOrDefault(s => s.Id == _configManager.Config.Server.CustomId);
            return customServer?.Name ?? "Custom";
        }

        var preset = PresetServers.GetById(_configManager.Config.Server.PresetId);
        return preset?.Name ?? "Unknown";
    }

    private void ToggleProtection()
    {
        _configManager.Config.State.Enabled = !_configManager.Config.State.Enabled;
        _configManager.Save();

        SetStatus(_configManager.Config.State.Enabled
            ? ConnectionStatus.Connecting
            : ConnectionStatus.Disconnected);
    }

    private void OpenSettings()
    {
        // Find and show the main window
        var mainWindow = System.Windows.Application.Current.Windows
            .OfType<Views.MainWindow>()
            .FirstOrDefault();

        if (mainWindow != null)
        {
            mainWindow.Show();
            mainWindow.WindowState = System.Windows.WindowState.Normal;
            mainWindow.Activate();
        }
    }

    private async Task TestConnectionAsync()
    {
        SetStatus(ConnectionStatus.Connecting);

        // This will be properly implemented with QuicConnectionTester
        await Task.Delay(500);

        SetStatus(ConnectionStatus.Connected);
    }

    private static System.Drawing.Icon CreatePlaceholderIcon(string color)
    {
        // Create a simple 16x16 icon using System.Drawing
        using var bitmap = new System.Drawing.Bitmap(16, 16);
        using var graphics = System.Drawing.Graphics.FromImage(bitmap);

        var brushColor = color switch
        {
            "Green" => System.Drawing.Color.LimeGreen,
            "Yellow" => System.Drawing.Color.Gold,
            "Red" => System.Drawing.Color.Crimson,
            _ => System.Drawing.Color.Gray
        };

        using var brush = new System.Drawing.SolidBrush(brushColor);
        graphics.FillEllipse(brush, 1, 1, 14, 14);

        // Draw a simple shield outline
        using var pen = new System.Drawing.Pen(System.Drawing.Color.White, 1);
        graphics.DrawEllipse(pen, 1, 1, 14, 14);

        return System.Drawing.Icon.FromHandle(bitmap.GetHicon());
    }

    public void Dispose()
    {
        if (_disposed) return;

        _trayIcon?.Dispose();
        _disposed = true;

        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Connection status states.
/// </summary>
public enum ConnectionStatus
{
    Disconnected,
    Connecting,
    Connected,
    Error
}
