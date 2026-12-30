using System.Text.RegularExpressions;

namespace DesignReviewMcp;

public class ExtensionSpec
{
    public string Package { get; set; } = "";
    public string Version { get; set; } = "latest";
    public bool AutoUpdate { get; set; } = true;

    public bool Valid() =>
        Regex.IsMatch(Package, @"\A(@[a-z0-9][a-z0-9._-]*/)?[a-z0-9][a-z0-9._-]*\z")
        && (Version == "latest" || Regex.IsMatch(Version, @"\A\d+\.\d+\.\d+\z"));
}
