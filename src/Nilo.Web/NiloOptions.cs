namespace Nilo.Web;

/// <summary>Server settings bound from the "Nilo" configuration section.</summary>
public sealed class NiloOptions
{
    public const string SectionName = "Nilo";

    /// <summary>Shared secret agents and the dashboard present to the server.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Generic webhook receiving alert POSTs. Empty disables delivery.</summary>
    public string WebhookUrl { get; set; } = string.Empty;

    /// <summary>Enables the daily retention sweep. Off by default; nothing is deleted while false.</summary>
    public bool RetentionEnabled { get; set; }

    /// <summary>Delete runs finished more than this many days ago. Null or non-positive disables run retention.</summary>
    public int? RunRetentionDays { get; set; }

    /// <summary>Delete sent alerts older than this many days. Unsent alerts are never deleted. Null or non-positive disables alert retention.</summary>
    public int? AlertRetentionDays { get; set; }

    /// <summary>
    /// Single trusted reverse-proxy IP whose X-Forwarded-For/X-Forwarded-Proto
    /// headers are honored. Empty disables forwarded-header processing.
    /// </summary>
    public string TrustedProxyIp { get; set; } = string.Empty;

    /// <summary>Apply EF migrations at startup. Set false when migrations run as a separate one-shot step (`--migrate`).</summary>
    public bool AutoMigrateOnStartup { get; set; } = true;
}
