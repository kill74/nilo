namespace Nilo.Web;

/// <summary>Server settings bound from the "Nilo" configuration section.</summary>
public sealed class NiloOptions
{
    public const string SectionName = "Nilo";

    /// <summary>Shared secret agents and the dashboard present to the server.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>Generic webhook receiving alert POSTs. Empty disables delivery.</summary>
    public string WebhookUrl { get; set; } = string.Empty;
}
