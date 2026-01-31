using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using Vectr.Configuration;

namespace Vectr.Services;

/// <summary>
/// Provides domain filtering (blocklist/whitelist) functionality.
/// </summary>
public class DomainFilterService
{
    private readonly ConfigManager _configManager;
    private readonly HttpClient _httpClient;
    
    // Compiled domain sets for fast lookup
    private HashSet<string> _blockedDomains = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _whitelistedDomains = new(StringComparer.OrdinalIgnoreCase);
    private List<Regex> _blockedPatterns = new();
    private List<Regex> _whitelistedPatterns = new();

    public DomainFilterService(ConfigManager configManager)
    {
        _configManager = configManager;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    /// <summary>
    /// Load all filter lists from config.
    /// </summary>
    public async Task LoadFiltersAsync()
    {
        var filter = _configManager.Config.Filter;
        
        _blockedDomains.Clear();
        _whitelistedDomains.Clear();
        _blockedPatterns.Clear();
        _whitelistedPatterns.Clear();

        // Load blocklists
        foreach (var source in filter.Blocklists)
        {
            await LoadListAsync(source, _blockedDomains, _blockedPatterns);
        }

        // Load whitelists
        foreach (var source in filter.Whitelists)
        {
            await LoadListAsync(source, _whitelistedDomains, _whitelistedPatterns);
        }
        
        // Trim excess capacity to save memory
        _blockedDomains.TrimExcess();
        _whitelistedDomains.TrimExcess();
        _blockedPatterns.TrimExcess();
        _whitelistedPatterns.TrimExcess();

        System.Diagnostics.Debug.WriteLine($"Filter loaded: {_blockedDomains.Count} blocked, {_whitelistedDomains.Count} whitelisted");
    }

    private async Task LoadListAsync(FilterListSource source, HashSet<string> exactSet, List<Regex> patternList)
    {
        var domains = source.Domains;

        // If URL type, fetch from remote
        if (source.Type == "url" && !string.IsNullOrEmpty(source.Source))
        {
            try
            {
                var content = await _httpClient.GetStringAsync(source.Source);
                domains = ParseDomainList(content);
                // Store domain count only, not full list (save memory)
                source.Domains = new List<string>(); // Clear to save memory
                source.DomainCount = domains.Count;
                source.LastUpdated = DateTime.UtcNow;
                _configManager.Save();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load filter from URL {source.Source}: {ex.Message}");
            }
        }
        // If file type, read from disk
        else if (source.Type == "file" && !string.IsNullOrEmpty(source.Source))
        {
            try
            {
                if (File.Exists(source.Source))
                {
                    var content = await File.ReadAllTextAsync(source.Source);
                    domains = ParseDomainList(content);
                    // Store domain count only, not full list (save memory)
                    source.Domains = new List<string>(); // Clear to save memory
                    source.DomainCount = domains.Count;
                    source.LastUpdated = DateTime.UtcNow;
                    _configManager.Save();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to load filter from file {source.Source}: {ex.Message}");
            }
        }

        // Add to lookup structures
        foreach (var domain in domains)
        {
            if (domain.StartsWith("*."))
            {
                // Wildcard pattern
                var pattern = "^" + Regex.Escape(domain[2..]).Replace("\\*", ".*") + "$";
                patternList.Add(new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled));
                // Also match subdomains
                patternList.Add(new Regex(@"^.+\." + Regex.Escape(domain[2..]) + "$", RegexOptions.IgnoreCase | RegexOptions.Compiled));
            }
            else
            {
                exactSet.Add(domain);
            }
        }
        
        // Release memory for temporary list
        domains = null;
    }

    /// <summary>
    /// Parse domain list from text content (hosts file format or plain list).
    /// </summary>
    private List<string> ParseDomainList(string content)
    {
        var domains = new List<string>();
        var lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            
            // Skip comments
            if (line.StartsWith("#") || line.StartsWith("!") || string.IsNullOrWhiteSpace(line))
                continue;

            // Handle hosts file format: "0.0.0.0 domain.com" or "127.0.0.1 domain.com"
            if (line.StartsWith("0.0.0.0") || line.StartsWith("127.0.0.1"))
            {
                var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    domains.Add(parts[1].ToLowerInvariant());
                }
            }
            else
            {
                // Plain domain format
                var domain = line.Split('#')[0].Trim(); // Remove inline comments
                if (!string.IsNullOrEmpty(domain))
                {
                    domains.Add(domain.ToLowerInvariant());
                }
            }
        }

        return domains;
    }

    /// <summary>
    /// Check if a domain should be blocked.
    /// Returns true if blocked, false if allowed or not listed.
    /// </summary>
    public FilterResult Check(string domain)
    {
        if (!_configManager.Config.Filter.Enabled)
            return FilterResult.NotListed;

        domain = domain.ToLowerInvariant().TrimEnd('.');

        // Whitelist takes priority
        if (_whitelistedDomains.Contains(domain))
            return FilterResult.Allowed;

        foreach (var pattern in _whitelistedPatterns)
        {
            if (pattern.IsMatch(domain))
                return FilterResult.Allowed;
        }

        // Check blocklist
        if (_blockedDomains.Contains(domain))
            return FilterResult.Blocked;

        foreach (var pattern in _blockedPatterns)
        {
            if (pattern.IsMatch(domain))
                return FilterResult.Blocked;
        }

        return FilterResult.NotListed;
    }

    /// <summary>
    /// Add a new filter list source.
    /// </summary>
    public void AddFilterList(bool isBlocklist, FilterListSource source)
    {
        if (isBlocklist)
            _configManager.Config.Filter.Blocklists.Add(source);
        else
            _configManager.Config.Filter.Whitelists.Add(source);
        
        _configManager.Save();
    }

    /// <summary>
    /// Remove a filter list source by ID.
    /// </summary>
    public void RemoveFilterList(bool isBlocklist, string id)
    {
        if (isBlocklist)
            _configManager.Config.Filter.Blocklists.RemoveAll(s => s.Id == id);
        else
            _configManager.Config.Filter.Whitelists.RemoveAll(s => s.Id == id);
        
        _configManager.Save();
    }

    public FilterConfig GetFilterConfig() => _configManager.Config.Filter;
}

public enum FilterResult
{
    NotListed,
    Allowed,
    Blocked
}
