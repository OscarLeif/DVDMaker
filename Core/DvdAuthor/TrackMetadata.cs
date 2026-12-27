namespace DVDMaker.Core.DvdAuthor;

public sealed class TrackMetadata
{
    public string Language { get; set; } = "";
    public int Content { get; set; } = 1;

    // ISO 639-2 source tags must be translated, never truncated. This table
    // also works in the application's invariant-globalization builds.
    public static string NormalizeLanguage(string? language)
    {
        var value = (language ?? "").Trim().ToLowerInvariant();
        if (value.Length == 2 && value.All(c => c is >= 'a' and <= 'z')) return value;
        foreach (var group in LanguageAliases.Split(' '))
        {
            var codes = group.Split(':');
            if (codes.Skip(1).Contains(value)) return codes[0];
        }
        return ""; // Unknown is preferable to incorrectly labeling a language.
    }

    private const string LanguageAliases =
        "en:eng es:spa fr:fra:fre de:deu:ger it:ita pt:por nl:nld:dut " +
        "zh:zho:chi ja:jpn ko:kor ru:rus uk:ukr pl:pol cs:ces:cze sk:slk:slo " +
        "ar:ara he:heb hi:hin bn:ben ta:tam te:tel ur:urd fa:fas:per " +
        "tr:tur el:ell:gre ro:ron:rum hu:hun bg:bul sr:srp hr:hrv sl:slv " +
        "sv:swe da:dan no:nor nb:nob nn:nno fi:fin is:isl:ice " +
        "id:ind ms:msa:may th:tha vi:vie ca:cat eu:eus:baq gl:glg " +
        "et:est lv:lav lt:lit sq:sqi:alb mk:mkd:mac hy:hye:arm ka:kat:geo " +
        "af:afr sw:swa ga:gle cy:cym:wel mt:mlt la:lat be:bel bs:bos " +
        "ne:nep si:sin ml:mal kn:kan mr:mar gu:guj pa:pan km:khm lo:lao " +
        "my:mya:bur mn:mon kk:kaz uz:uzb az:aze am:amh zu:zul";
}
