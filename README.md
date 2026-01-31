# 🛡️ Vectr DNS Client

A modern, privacy-focused DNS client for Windows that routes your DNS queries through encrypted protocols (DNS over QUIC, DNS over HTTPS, DNS over TLS).

![.NET](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2B-0078D6?logo=windows)
![License](https://img.shields.io/badge/License-MIT-green)

> [!WARNING]
> **⚠️ Project Status: Experimental / Under Development**
> 
> This project is **not stable** and is currently in early development. Expect bugs, breaking changes, and incomplete features. Use at your own risk and avoid using in production environments.
> 
> Known issues:
> - Connection stability issues on certain networks
> - Potential DNS resolution loops in edge cases
> - Memory leaks during extended use
> - UI may become unresponsive during heavy DNS traffic

## ✨ Features

- **🔒 Encrypted DNS Protocols**
  - **DNS over QUIC (DoQ)** - RFC 9250 compliant, fastest and most modern protocol
  - **DNS over HTTPS (DoH)** - RFC 8484 compliant, works everywhere
  - **DNS over TLS (DoT)** - RFC 7858 compliant, industry standard

- **🎯 Domain Filtering**
  - Block ads, trackers, and malware domains
  - Support for blocklists and whitelists
  - Import from URL (hosts file format) or local files
  - Wildcard pattern matching support

- **🖥️ User-Friendly Interface**
  - Modern WPF-based UI with dark/light theme support
  - System tray integration for background operation
  - First-run setup wizard
  - Real-time connection status and statistics

- **⚡ Performance**
  - Local DNS proxy on port 53
  - Low latency with intelligent connection management
  - Background reconnection on network changes

- **🔧 Preset DNS Servers**
  - AdGuard DNS (Primary & Family)
  - Quad9 (Security-focused)
  - NextDNS (Customizable)
  - Custom server support

## 📋 Requirements

- **Operating System**: Windows 10 version 1809 (build 17763) or later
- **Runtime**: .NET 8.0 Runtime
- **Privileges**: Administrator rights (required to set system DNS)

## 🚀 Installation

### Option 1: Download Release
1. Go to the [Releases](../../releases) page
2. Download the latest `Vectr.exe` (self-contained single file)
3. Run the application as Administrator

### Option 2: Build from Source

```bash
# Clone the repository
git clone https://github.com/yourusername/vectr-dns-client.git
cd vectr-dns-client/vectr-dns-client-app

# Restore dependencies
dotnet restore

# Build
dotnet build

# Or publish as single-file executable
dotnet publish -c Release
```

## 📖 Usage

### First Run
1. Launch Vectr as Administrator
2. Complete the setup wizard:
   - Select your preferred DNS server
   - Test connection
   - Enable protection

### Main Features

#### Enabling Protection
Click the power button on the home page to enable DNS protection. Vectr will:
1. Connect to your selected encrypted DNS server
2. Start a local DNS proxy on `127.0.0.1:53`
3. Configure Windows to use the local proxy

#### Selecting DNS Servers
Navigate to the **Servers** page to:
- Choose from preset servers (AdGuard, Quad9, NextDNS)
- Add custom servers with any supported protocol
- Test server latency before connecting

#### Domain Filtering
On the **Filter** page you can:
- Enable/disable filtering
- Add blocklists from URLs (supports hosts file format)
- Add custom blocklist/whitelist entries
- Manage existing filter lists

#### Viewing Logs
The **Logs** page shows:
- DNS query history
- Blocked domain attempts
- Connection events
- Error messages

## 🏗️ Project Structure

```
vectr-dns-client-app/
├── Configuration/
│   ├── ConfigManager.cs      # Settings persistence
│   ├── PresetServers.cs      # Built-in DNS server list
│   └── VectrConfig.cs        # Configuration model
├── Dns/
│   ├── DnsMessage.cs         # DNS protocol implementation
│   ├── DnsProxyServer.cs     # Local UDP DNS proxy
│   ├── DoqClient.cs          # DNS over QUIC client
│   ├── DohClient.cs          # DNS over HTTPS client
│   ├── DotClient.cs          # DNS over TLS client
│   └── IDnsClient.cs         # DNS client interface
├── Platform/
│   └── SystemDnsManager.cs   # Windows DNS configuration
├── Services/
│   ├── VectrService.cs       # Core orchestration service
│   ├── DomainFilterService.cs # Blocklist/whitelist handler
│   ├── LoggingService.cs     # Application logging
│   ├── NotificationService.cs # Windows toast notifications
│   └── TrayIconManager.cs    # System tray integration
├── ViewModels/
│   ├── MainViewModel.cs      # Main window view model
│   └── FirstRunViewModel.cs  # Setup wizard view model
├── Views/
│   ├── MainWindow.xaml       # Main application window
│   ├── FirstRunWindow.xaml   # Setup wizard
│   ├── HomePage.xaml         # Dashboard page
│   ├── ServersPage.xaml      # DNS server management
│   ├── FilterPage.xaml       # Domain filtering
│   ├── LogsPage.xaml         # Query logs viewer
│   └── SettingsPage.xaml     # Application settings
└── Themes/
    └── (Theme resources)
```

## ⚙️ Configuration

Configuration is stored in `%APPDATA%\Vectr\config.json`:

```json
{
  "server": {
    "presetId": "adguard",
    "customServers": []
  },
  "filter": {
    "enabled": true,
    "blocklists": [],
    "whitelists": []
  },
  "options": {
    "startWithWindows": false,
    "minimizeOnStartup": false,
    "showNotifications": true
  }
}
```

## 🔐 Supported DNS Server URL Formats

| Protocol | URL Format | Default Port |
|----------|------------|--------------|
| DoQ | `quic://dns.example.com:853` | 853 |
| DoH | `https://dns.example.com/dns-query` | 443 |
| DoT | `tls://dns.example.com:853` | 853 |

## 🛠️ Technical Details

### Technologies Used
- **Framework**: .NET 8.0 with WPF
- **Architecture**: MVVM with CommunityToolkit.Mvvm
- **Dependency Injection**: Microsoft.Extensions.DependencyInjection
- **QUIC Support**: System.Net.Quic (native Windows QUIC via msquic)

### DNS Protocol Implementation
- Full DNS message parsing and serialization
- Support for A, AAAA, CNAME, MX, TXT, and other record types
- Automatic connection recovery with background reconnection
- Bootstrap DNS resolution to prevent resolution loops

## 🤝 Contributing

Contributions are welcome! Please feel free to submit a Pull Request.

1. Fork the repository
2. Create your feature branch (`git checkout -b feature/AmazingFeature`)
3. Commit your changes (`git commit -m 'Add some AmazingFeature'`)
4. Push to the branch (`git push origin feature/AmazingFeature`)
5. Open a Pull Request

## 📄 License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.

## 🙏 Acknowledgments

- [AdGuard DNS](https://adguard-dns.io/) - Primary preset DNS provider
- [NextDNS](https://nextdns.io/) - Customizable DNS provider
- [Hardcodet.NotifyIcon.Wpf](https://github.com/hardcodet/wpf-notifyicon) - System tray support

---

<p align="center">Made with ❤️ for privacy-conscious users</p>
