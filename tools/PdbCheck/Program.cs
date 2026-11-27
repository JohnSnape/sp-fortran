using System;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;

// PdbCheck PROGRAM.pdb [SOURCE.f]: lists the source documents in a portable PDB and, for each
// method, the source lines its sequence points map to. This is what the Visual Studio debugger
// uses for breakpoints and stepping, so it shows whether F5 will step through the .f file.
static class PdbCheck
{
    static int Main(string[] a)
    {
        using var fs = File.OpenRead(a[0]);
        using var prov = MetadataReaderProvider.FromPortablePdbStream(fs);
        var r = prov.GetMetadataReader();
        foreach (var dh in r.Documents)
        {
            var d = r.GetDocument(dh);
            Console.WriteLine("document: " + r.GetString(d.Name));
        }
        string filter = a.Length > 1 ? Path.GetFileName(a[1]) : null;
        foreach (var mh in r.MethodDebugInformation)
        {
            var mi = r.GetMethodDebugInformation(mh);
            var pts = mi.GetSequencePoints().Where(p => !p.IsHidden).ToList();
            if (pts.Count == 0) continue;
            var doc = r.GetString(r.GetDocument(pts[0].Document.IsNil ? mi.Document : pts[0].Document).Name);
            if (filter != null && !doc.EndsWith(filter, StringComparison.OrdinalIgnoreCase)) continue;
            var lines = pts.Select(p => p.StartLine).Distinct().OrderBy(x => x).ToList();
            if (Environment.GetEnvironmentVariable("PDBCHECK_COLUMNS") == "1")
                foreach (var p in pts) Console.WriteLine("   line " + p.StartLine + " col " + p.StartColumn + "-" + p.EndColumn + (p.EndLine != p.StartLine ? " to line " + p.EndLine : ""));
            Console.WriteLine("method token 0x" + (0x06000000 | System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(mh)).ToString("X8")
                + ": " + pts.Count + " sequence points in " + Path.GetFileName(doc) + ", lines " + string.Join(",", lines));
        }
        return 0;
    }
}
