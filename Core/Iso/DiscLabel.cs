namespace DVDMaker.Core.Iso;

public static class DiscLabel
{
    // 128-byte ASCII UDF dstring minus compression and length bytes.
    public static string Display(string title)
    {
        var label = new string(title.Select(c => c is >= ' ' and <= '~' ? c : '_').ToArray()).Trim();
        if (label.Length == 0 || label.All(c => c == '_')) label = "DVD_VIDEO";
        return label.Length > 126 ? label[..126].TrimEnd() : label;
    }

    public static string Compatibility(string title)
    {
        var label = new string(title.ToUpperInvariant()
            .Select(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9' ? c : '_').ToArray()).Trim('_');
        if (label.Length == 0) label = "DVD_VIDEO";
        return label.Length > 30 ? label[..30] : label;
    }
}
