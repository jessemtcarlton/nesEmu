using NesCore.Display;

/// <summary>
/// shaders &lt;outDir&gt; [glslangValidator]: writes the shared filter shaders as the Android renderer compiles them
/// (GLSL ES 3.00: filter-N.frag + quad.vert) and, given a glslangValidator path, validates each one.
/// (The HLSL flavour is compiled by BeamRacer.exe --selftest.)
/// </summary>
static class ShaderDump
{
    public static int Run(string[] a)
    {
        string dir = a.Length > 1 ? a[1] : "shaders";
        Directory.CreateDirectory(dir);
        var files = new List<string> { Path.Combine(dir, "quad.vert") };
        File.WriteAllText(files[0], ShaderSources.GlslVertex);
        foreach (int p in ShaderSources.AllPrograms)
        {
            string f = Path.Combine(dir, $"filter-{p}.frag");
            File.WriteAllText(f, ShaderSources.GlslFragment(p));
            File.WriteAllText(Path.Combine(dir, $"filter-{p}.hlsl"), ShaderSources.Hlsl(p));
            files.Add(f);
        }
        string srgb = Path.Combine(dir, "filter-crt-srgb.frag"); // the Android CRT variant reading an sRGB texture
        File.WriteAllText(srgb, ShaderSources.GlslFragment((int)FilterMode.Crt, srgbTexture: true));
        files.Add(srgb);
        if (a.Length < 3) { Console.WriteLine($"shaders: wrote {files.Count} GLSL ES files to {dir}"); return 0; }
        int fail = 0;
        foreach (var f in files)
        {
            var psi = new System.Diagnostics.ProcessStartInfo(a[2], $"\"{f}\"") { RedirectStandardOutput = true, RedirectStandardError = true };
            using var pr = System.Diagnostics.Process.Start(psi)!;
            string o = pr.StandardOutput.ReadToEnd() + pr.StandardError.ReadToEnd();
            pr.WaitForExit();
            bool ok = pr.ExitCode == 0;
            if (!ok) fail++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {Path.GetFileName(f)}{(ok ? "" : "\n" + o.Trim())}");
        }
        Console.WriteLine(fail == 0 ? "shaders: ALL PASS" : $"shaders: {fail} FAILED");
        return fail == 0 ? 0 : 1;
    }
}
