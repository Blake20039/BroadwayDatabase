using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Broadway.Configuration;

public enum DescriptionSource
{
    /// <summary>Introduction of the show's Wikipedia article.</summary>
    Summary,

    /// <summary>Full plot. Contains spoilers.</summary>
    Plot,

    /// <summary>Playbill's short synopsis.</summary>
    Synopsis
}

public class PluginConfiguration : BasePluginConfiguration
{
    public DescriptionSource Description { get; set; } = DescriptionSource.Summary;

    public bool AddRunDetails { get; set; } = true;

    public int MaxCast { get; set; } = 50;

    public bool IncludeReplacements { get; set; }

    public bool IncludeUnderstudies { get; set; }

    public int CacheDays { get; set; } = 7;

    /// <summary>Gets or sets an email or website sent to Wikimedia only, which allows far more requests to clients that give one.</summary>
    public string WikimediaContact { get; set; } = string.Empty;

    /// <summary>Gets or sets the user's own New York Public Library API key. Without one, the library is not used.</summary>
    public string NyplKey { get; set; } = string.Empty;
}
