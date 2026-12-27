// Public facade: authors a complete menu-less VIDEO_TS folder (one titleset,
// one title, one PGC) from a single ffmpeg-produced MPEG-2 program stream,
// following dvdauthor's pipeline: FindVobus -> MarkChapters -> setattr ->
// WriteIFOs -> FixVobus -> ScanIfo -> TocGen.
//
// Ported from dvdauthor 0.7.2 dvdauthor.c / dvdcli.c (dvdauthor_vts_gen,
// dvdauthor_vmgm_gen, parsechapters, validatesummary, source_add_cell; GPL-2+),
// Copyright (C) 2002-2016 the dvdauthor authors.
// This file is part of DVDMaker, licensed GPL-2.0-or-later; see LICENSE.

namespace DVDMaker.Core.DvdAuthor;

/// <summary>Options for <see cref="DvdAuthorRunner.Author"/>.</summary>
public sealed class AuthorOptions
{
    public required bool Pal;
    public required bool Wide;                       // 16:9

    /// <summary>
    /// Two-letter lowercase audio language declared for the AC-3 track
    /// (like &lt;audio lang="xx"/&gt;). Any other length (e.g. "") declares no
    /// audio language, matching a config without an &lt;audio&gt; tag.
    /// </summary>
    public string AudioLang { get; init; } = "en";

    public IReadOnlyList<string> AudioLanguages { get; init; } = Array.Empty<string>();

    /// <summary>null =&gt; no subpicture stream declared.</summary>
    public string? SubLang { get; init; }

    public IReadOnlyList<string> SubLanguages { get; init; } = Array.Empty<string>();
    public IReadOnlyList<int> AudioContents { get; init; } = Array.Empty<int>();
    public IReadOnlyList<int> SubContents { get; init; } = Array.Empty<int>();
    public int DefaultAudioTrack { get; init; }
    public int DefaultSubtitleTrack { get; init; } = -1;

    public IReadOnlyList<double> ChapterSeconds { get; init; } = new[] { 0.0 };

    /// <summary>16 entries 0x00YYCrCb; null =&gt; all slots unused (written as 0x00108080).</summary>
    public uint[]? PgcPalette { get; init; }
}

public static class DvdAuthorRunner
{
    /// <summary>
    /// Author a VIDEO_TS folder from <paramref name="inputPs"/> (seekable, positioned
    /// at 0). Produces VTS_01_1..N.VOB, VTS_01_0.IFO/.BUP and VIDEO_TS.IFO/.BUP in
    /// <paramref name="videoTsDir"/> (created/emptied by the caller).
    /// </summary>
    public static void Author(Stream inputPs, string videoTsDir, AuthorOptions options,
        Action<double>? progress = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inputPs);
        ArgumentNullException.ThrowIfNull(videoTsDir);
        ArgumentNullException.ThrowIfNull(options);
        if (options.PgcPalette != null && options.PgcPalette.Length != 16)
            throw new ArgumentException("PgcPalette must have exactly 16 entries", nameof(options));
        Directory.CreateDirectory(videoTsDir);

        // ---- build the title model (mirrors the XML-driven setup in dvdcli.c) ----
        var vg = new VobGroup
        {
            DefaultVideoFormat = options.Pal ? VideoFormat.Pal : VideoFormat.Ntsc,
        };
        // <video format=.../> and aspect=... presets (pgcgroup_set_video_attr)
        vg.Vd.Format = options.Pal ? VideoFormat.Pal : VideoFormat.Ntsc;
        vg.Vd.Aspect = options.Wide ? VideoAspect.A16x9 : VideoAspect.A4x3;

        // <audio lang="xx"/>: declares track 0 with a language code (dvdauthor.c:490-498)
        var audioLanguages = options.AudioLanguages.Count > 0 ? options.AudioLanguages : new[] { options.AudioLang };
        if (audioLanguages.Count > 8) throw new ArgumentException("At most 8 DVD audio tracks are supported.", nameof(options));
        for (var i = 0; i < audioLanguages.Count; i++)
        {
            var lang = TrackMetadata.NormalizeLanguage(audioLanguages[i]);
            if (options.AudioLanguages.Count == 0 && lang.Length == 0) continue;
            vg.NumAudioTracks = i + 1;
            vg.Ad[i].Format = AudioFormat.Ac3;
            vg.Ad[i].Aid = i + 1;
            vg.Ad[i].Content = i < options.AudioContents.Count ? options.AudioContents[i] : 0;
            if (lang.Length != 2) continue;
            vg.Ad[i].LangPresent = LangPresent.Lang;
            vg.Ad[i].Lang0 = (byte)char.ToLowerInvariant(lang[0]);
            vg.Ad[i].Lang1 = (byte)char.ToLowerInvariant(lang[1]);
        }
        // <subpicture lang="xx"/> (dvdauthor.c:536-544)
        var subLanguages = options.SubLanguages.Count > 0 ? options.SubLanguages :
            options.SubLang is { Length: 2 } ? new[] { options.SubLang } : Array.Empty<string>();
        if (subLanguages.Count > 32) throw new ArgumentException("At most 32 DVD subtitle tracks are supported.", nameof(options));
        for (var i = 0; i < subLanguages.Count; i++)
        {
            var lang = TrackMetadata.NormalizeLanguage(subLanguages[i]);
            vg.NumSubpictureTracks = i + 1;
            vg.Sp[i].Content = i < options.SubContents.Count ? options.SubContents[i] : 0;
            for (int mode = 0; mode < 4; mode++)
                vg.Sp[i].IdMap[mode] = (byte)((Attributes.GetSubpMask(vg.Vd) & (1 << mode)) != 0 ? 128 + i : 0);
            if (lang.Length != 2) continue;
            vg.Sp[i].LangPresent = LangPresent.Lang;
            vg.Sp[i].Lang0 = (byte)char.ToLowerInvariant(lang[0]);
            vg.Sp[i].Lang1 = (byte)char.ToLowerInvariant(lang[1]);
        }

        var pgc = new PgcInfo();
        if (options.DefaultAudioTrack >= 0 && options.DefaultAudioTrack < audioLanguages.Count)
            pgc.DefaultAudioTrack = options.DefaultAudioTrack;
        if (options.DefaultSubtitleTrack >= 0 && options.DefaultSubtitleTrack < subLanguages.Count)
            pgc.DefaultSubtitleTrack = options.DefaultSubtitleTrack;
        if (options.PgcPalette != null)
        {
            // Sanctioned deviation from the reference: the PGC palette is supplied by
            // the caller instead of being collected through the spumux dvdauthor-data
            // colormap/remap machinery; SET_COLOR nibbles in incoming SPU packets are
            // already final PGC indexes.
            for (int i = 0; i < 16; i++)
                pgc.Colors.Color[i] = options.PgcPalette[i];
        }

        var source = new SourceFile();
        BuildCells(source, options.ChapterSeconds);
        // validatesummary (dvdauthor.c:1474-1489): first cell of a PGC must be a chapter
        if (source.Cells.Count != 0 && source.Cells[0].IsChapter != CellType.ChapterProgram)
            source.Cells[0].IsChapter = CellType.ChapterProgram;
        pgc.Sources.Add(source);

        var vob = new Vob { ProgChain = pgc };
        source.Vob = vob;
        vg.Vobs.Add(vob);
        vg.AllPgcs.Add(pgc);

        // ---- dvdauthor_vts_gen (dvdauthor.c:1965-2020) ----
        string fbase = Path.Combine(videoTsDir, "VTS_01");
        var scanner = new VobScanner(vg);
        scanner.FindVobus(fbase, inputPs, progress, ct);
        VobScanner.MarkChapters(vg);
        Attributes.SetAttr(vg);
        IfoWriter.WriteIfos(fbase, vg, vg.AllPgcs);
        NavFixer.FixVobus(fbase, vg, progress, ct);

        // ---- dvdauthor_vmgm_gen (dvdauthor.c:1857-1963): scan the VTS IFO, build the VMG ----
        ct.ThrowIfCancellationRequested();
        VtsDef vts = IfoWriter.ScanIfo(fbase + "_0.IFO");
        // With no VMGM menu video, the frame rate for the VMG comes from the default
        // video format (set_video_format_attr on the empty menu vobgroup).
        int vmgRateDenom = options.Pal ? 90000 : 90090;
        IfoWriter.TocGen(new[] { vts }, vmgRateDenom, Path.Combine(videoTsDir, "VIDEO_TS.IFO"));
        IfoWriter.TocGen(new[] { vts }, vmgRateDenom, Path.Combine(videoTsDir, "VIDEO_TS.BUP"));
        progress?.Invoke(1.0);
    }

    /// <summary>
    /// parsechapters (dvdcli.c:182-203): ascending timestamps become cell boundaries;
    /// the final cell runs to the end of the VOB (endtime -1).
    /// </summary>
    private static void BuildCells(SourceFile src, IReadOnlyList<double> chapterSeconds)
    {
        double last = 0;
        CellType lastchap = CellType.Neither;
        foreach (double total in chapterSeconds)
        {
            if (total > last)
            {
                AddCell(src, last, total, lastchap, 0);
                last = total;
                lastchap = CellType.ChapterProgram;
            }
            else if (total == last)
                lastchap = CellType.ChapterProgram;
        }
        AddCell(src, last, -1, lastchap, 0);
    }

    /// <summary>source_add_cell (dvdauthor.c:1536-1552).</summary>
    private static void AddCell(SourceFile src, double starttime, double endtime, CellType chap, int pause)
    {
        src.Cells.Add(new CellInfo
        {
            StartPts = (long)(starttime * 90000 + .5),
            EndPts = (long)(endtime * 90000 + .5),
            IsChapter = chap,
            PauseLen = pause,
        });
    }
}
