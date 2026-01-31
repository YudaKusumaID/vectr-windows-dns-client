using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;

namespace Vectr.Platform;

/// <summary>
/// Manages Windows system DNS settings.
/// Uses netsh commands to modify DNS configuration.
/// </summary>
public class SystemDnsManager
{
    private readonly Configuration.ConfigManager _configManager;

    public SystemDnsManager(Configuration.ConfigManager configManager)
    {
        _configManager = configManager;
    }

    /// <summary>
    /// Set system DNS to localhost (127.0.0.1) for DNS proxy.
    /// Backs up original DNS settings first.
    /// </summary>
    public async Task<bool> EnableLocalDnsAsync()
    {
        try
        {
            // Get active network adapter
            var adapterName = GetActiveNetworkAdapterName();
            if (string.IsNullOrEmpty(adapterName))
            {
                throw new InvalidOperationException("No active network adapter found");
            }

            // Backup current DNS settings
            var currentDns = await GetCurrentDnsServersAsync(adapterName);
            _configManager.Config.Backup = new Configuration.BackupConfig
            {
                NetworkAdapter = adapterName,
                OriginalDns = currentDns
            };
            _configManager.Save();

            // Set DNS to localhost
            var result = await RunNetshAsync($"interface ip set dns \"{adapterName}\" static 127.0.0.1");
            
            return result.Success;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to enable local DNS: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Restore original DNS settings from backup.
    /// </summary>
    public async Task<bool> RestoreOriginalDnsAsync()
    {
        try
        {
            var backup = _configManager.Config.Backup;
            if (backup == null || string.IsNullOrEmpty(backup.NetworkAdapter))
            {
                // No backup, try to set DHCP
                var adapterName = GetActiveNetworkAdapterName();
                if (!string.IsNullOrEmpty(adapterName))
                {
                    await RunNetshAsync($"interface ip set dns \"{adapterName}\" dhcp");
                }
                return true;
            }

            var adapterName2 = backup.NetworkAdapter;

            if (backup.OriginalDns.Count == 0)
            {
                // Was using DHCP
                await RunNetshAsync($"interface ip set dns \"{adapterName2}\" dhcp");
            }
            else
            {
                // Restore static DNS
                var primaryDns = backup.OriginalDns[0];
                await RunNetshAsync($"interface ip set dns \"{adapterName2}\" static {primaryDns}");

                // Add secondary DNS if exists
                for (int i = 1; i < backup.OriginalDns.Count; i++)
                {
                    await RunNetshAsync($"interface ip add dns \"{adapterName2}\" {backup.OriginalDns[i]} index={i + 1}");
                }
            }

            // Clear backup
            _configManager.Config.Backup = null;
            _configManager.Save();

            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to restore DNS: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Get the name of the active network adapter.
    /// </summary>
    public static string? GetActiveNetworkAdapterName()
    {
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Where(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Where(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                .OrderByDescending(n => n.Speed)
                .ToList();

            // Prefer Ethernet over WiFi
            var ethernet = interfaces.FirstOrDefault(n =>
                n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                n.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet);

            if (ethernet != null)
                return ethernet.Name;

            // Fall back to any active interface
            return interfaces.FirstOrDefault()?.Name;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Get current DNS servers for a network adapter.
    /// </summary>
    public static async Task<List<string>> GetCurrentDnsServersAsync(string adapterName)
    {
        var result = await RunNetshAsync($"interface ip show dns \"{adapterName}\"");
        if (!result.Success)
            return new List<string>();

        var dnsServers = new List<string>();
        
        // Parse netsh output for DNS servers
        var lines = result.Output.Split('\n');
        foreach (var line in lines)
        {
            // Match IP addresses in the output
            var match = Regex.Match(line, @"(\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3})");
            if (match.Success)
            {
                var ip = match.Groups[1].Value;
                if (ip != "127.0.0.1") // Don't backup our own localhost
                {
                    dnsServers.Add(ip);
                }
            }
        }

        return dnsServers;
    }

    /// <summary>
    /// Check if current DNS is set to localhost.
    /// </summary>
    public static async Task<bool> IsLocalDnsActiveAsync()
    {
        var adapterName = GetActiveNetworkAdapterName();
        if (string.IsNullOrEmpty(adapterName))
            return false;

        var result = await RunNetshAsync($"interface ip show dns \"{adapterName}\"");
        if (!result.Success) return false;

        // Check raw output for 127.0.0.1
        return result.Output.Contains("127.0.0.1");
    }

    /// <summary>
    /// Ensure System DNS is NOT 127.0.0.1. 
    /// If it is, restore defaults (DHCP) or backup.
    /// This prevents resolution loops on startup.
    /// </summary>
    public async Task EnsureCleanDnsStateAsync()
    {
        if (await IsLocalDnsActiveAsync())
        {
            Debug.WriteLine("System DNS is 127.0.0.1 - Cleaning up...");
            await RestoreOriginalDnsAsync();
        }
    }

    private static async Task<NetshResult> RunNetshAsync(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                Verb = "runas" // Requires elevation
            };

            using var process = Process.Start(psi);
            if (process == null)
            {
                return new NetshResult(false, "", "Failed to start netsh");
            }

            var output = await process.StandardOutput.ReadToEndAsync();
            var error = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            return new NetshResult(
                process.ExitCode == 0,
                output,
                error
            );
        }
        catch (Exception ex)
        {
            return new NetshResult(false, "", ex.Message);
        }
    }

    private record NetshResult(bool Success, string Output, string Error);
}
