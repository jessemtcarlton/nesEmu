using System.Diagnostics;
using NesCore.Media;

/// <summary>
/// <c>NesTest chdverify &lt;file.chd|dir&gt;... [--extract &lt;dir&gt;]</c>: decodes every hunk of each CHD (checking each hunk's
/// CRC-16 and both SHA-1s of the header), lists its codecs and tracks and the decoding speed. With --extract, also writes the
/// disc's sectors as the CD layer reads them (one .bin of 2352-byte sectors from LBA 0 to the lead-out) to compare with chdman's
/// extractcd. With --cue, compares every sector, the table of contents and the identity with the same disc as a cue sheet
/// (chdman's extractcd of it, or the cue sheet it was made from). Read-only on the CHDs.
/// </summary>
static class ChdVerify
{
    public static int Run(string[] args)
    {
        string? extract = null, cue = null;
        var files = new List<string>();
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--extract" && i + 1 < args.Length) extract = args[++i];
            else if (args[i] == "--cue" && i + 1 < args.Length) cue = args[++i];
            else if (Directory.Exists(args[i])) files.AddRange(Directory.EnumerateFiles(args[i], "*.chd", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase));
            else files.Add(args[i]);
        }
        if (files.Count == 0) { Console.WriteLine("usage: NesTest chdverify <file.chd|dir>... [--extract <dir>]"); return 2; }
        int bad = 0;
        long totalBytes = 0;
        double totalSeconds = 0;
        foreach (var f in files)
        {
            string name = Path.GetFileName(f);
            try
            {
                var sw = Stopwatch.StartNew();
                using var chd = ChdFile.Open(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan));
                string? problem = chd.Verify();
                double s = sw.Elapsed.TotalSeconds;
                totalBytes += chd.LogicalBytes;
                totalSeconds += s;
                Console.WriteLine($"{(problem == null ? "PASS" : "FAIL")}  {name}: {chd.HunkCount} hunks, {chd.LogicalBytes / 1e6:F1} MB, codecs {string.Join(',', chd.Codecs)}, " +
                    $"{chd.LogicalBytes / 1e6 / s:F1} MB/s{(problem == null ? "" : " - " + problem)}");
                if (problem != null) bad++;
                if (chd.UnitBytes != ChdFile.CdFrameBytes) continue;
                using var cd = CdImage.Open(f);
                Console.WriteLine($"      {cd.Tracks.Count} tracks, lead-out {cd.LeadOut}, id {cd.Id:X8}: " +
                    string.Join(' ', cd.Tracks.Select(t => $"{t.Number}:{t.Type}@{t.Start}+{t.Length}(pre {t.Pregap})")));
                if (cue != null && !SameDisc(cd, cue)) bad++;
                if (extract != null)
                {
                    Directory.CreateDirectory(extract);
                    using var o = File.Create(Path.Combine(extract, Path.ChangeExtension(name, ".bin")));
                    var buf = new byte[CdImage.RawSectorSize];
                    for (int lba = 0; lba < cd.LeadOut; lba++)
                    {
                        if (!cd.ReadRaw(lba, buf)) { Console.WriteLine($"FAIL  {name}: sector {lba} unreadable"); bad++; break; }
                        o.Write(buf);
                    }
                }
            }
            catch (InvalidDataException e) { Console.WriteLine($"FAIL  {name}: {e.Message}"); bad++; }
        }
        if (totalSeconds > 0) Console.WriteLine($"chdverify: {files.Count - bad}/{files.Count} good, {totalBytes / 1e6 / totalSeconds:F1} MB/s overall");
        return bad == 0 ? 0 : 1;
    }

    static bool SameDisc(CdImage chd, string cuePath)
    {
        using var cue = CdImage.Open(cuePath);
        string toc(CdImage c) => string.Join(' ', c.Tracks.Select(t => $"{t.Number}:{t.Type}:{t.Control}@{t.Start}+{t.Length}/{t.Pregap}")) + " lead-out " + c.LeadOut;
        if (toc(chd) != toc(cue)) { Console.WriteLine($"FAIL  table of contents differs:\n      chd {toc(chd)}\n      cue {toc(cue)}"); return false; }
        var a = new byte[CdImage.RawSectorSize];
        var b = new byte[CdImage.RawSectorSize];
        var qa = new byte[12];
        var qb = new byte[12];
        for (int lba = -Msf.LeadInOffset; lba < cue.LeadOut + 10; lba++)
        {
            bool ra = chd.ReadRaw(lba, a), rb = cue.ReadRaw(lba, b);
            chd.SubQ(lba, qa); cue.SubQ(lba, qb);
            if (ra != rb || !a.AsSpan().SequenceEqual(b) || !qa.AsSpan().SequenceEqual(qb)) { Console.WriteLine($"FAIL  sector {lba} differs from the cue sheet's"); return false; }
        }
        bool same = chd.Id == cue.Id && chd.Identity().AsSpan().SequenceEqual(cue.Identity());
        Console.WriteLine($"{(same ? "PASS" : "FAIL")}  every sector, subchannel Q and the identity ({chd.Id:X8} / {cue.Id:X8}) match {Path.GetFileName(cuePath)}");
        return same;
    }
}
