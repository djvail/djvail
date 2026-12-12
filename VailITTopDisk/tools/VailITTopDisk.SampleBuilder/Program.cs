using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using VailITTopDisk.Core;
using VailITTopDisk.Scanning;
using VailITTopDisk.Scanning.Ntfs;
using VailITTopDisk.Reporting;

namespace VailITTopDisk.SampleBuilder
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length < 1) return Usage();
            switch (args[0].ToLowerInvariant())
            {
                case "scan":
                    if (args.Length < 2) return Usage();
                    return Report(ScanFolder(args[1]), args.Length > 2 ? args[2] : null);
                case "mft":
                    if (args.Length < 2) return Usage();
                    return Report(ScanImage(args[1], args.Length > 3 ? args[3] : "X:\\", Environment.GetEnvironmentVariable("TOPDISK_NOSYSTEM") == "1"), args.Length > 2 ? args[2] : null);
                case "demo":
                    return Report(DemoData.Create(), args.Length > 1 ? args[1] : ".");
                default:
                    return Usage();
            }
        }

        private static int Usage()
        {
            Console.WriteLine("Usage: scan <folder> [outdir] | mft <ntfs-image> [outdir] | demo <outdir>");
            return 1;
        }

        private static ScanOptions DefaultOptions()
        {
            return new ScanOptions { TopCount = 1000, MapDetailBytes = 1L << 20, IncludeHidden = true, IncludeSystem = true };
        }

        private static ScanResult ScanFolder(string folder)
        {
            var o = DefaultOptions();
            o.Targets.Add(Path.GetFullPath(folder));
            return ScanCoordinator.Run(o, new ManagedLister(), null, false, null, CancellationToken.None);
        }

        /// <summary>Runs the fast NTFS engine against an image file, the way it runs against \\.\C: on Windows.</summary>
        private static ScanResult ScanImage(string image, string target, bool noSystem)
        {
            var o = DefaultOptions();
            o.Engine = ScanEngine.FastNtfs;
            if (noSystem) o.IncludeSystem = false;
            var b = new ScanBuilder(o);
            var result = new ScanResult();
            using (var r = new StreamVolumeReader(File.OpenRead(image)))
            {
                var p = new MftParser(r);
                Console.WriteLine("Sector {0}, cluster {1}, record {2}, records {3}", p.BytesPerSector, p.BytesPerCluster, p.RecordSize, p.RecordCount);
                var s = new MftScanner(b, new CompiledFilter(o), CancellationToken.None, (ph, f) => { });
                var roots = s.Scan(p, "X:\\", new List<string> { target });
                b.Finish(result, roots);
            }
            return result;
        }

        private static int Report(ScanResult r, string outDir)
        {
            Console.WriteLine("Files seen {0}, matched {1}, bytes {2}, folders {3}, skipped {4}",
                r.FilesSeen, r.FilesMatched, r.BytesMatched, r.FoldersScanned, r.SkippedTotal);
            foreach (var f in r.TopFiles.GetRange(0, Math.Min(15, r.TopFiles.Count)))
                Console.WriteLine("  {0,12}  {1}", f.Size, f.FullPath);
            foreach (var root in r.Roots) Dump(root, 0, 2);
            if (outDir == null) return 0;
            Directory.CreateDirectory(outDir);
            var m = new ReportModel(r, 500, "1.0.0");
            string b = Path.Combine(outDir, r.IsDemo ? "Sample_Report" : m.BaseFileName);
            HtmlReport.Write(m, b + ".html");
            Console.WriteLine("Wrote " + b + ".html");
            PdfReport.Write(m, b + ".pdf", false);
            Console.WriteLine("Wrote " + b + ".pdf");
            foreach (var f in CsvReport.Write(m, b)) Console.WriteLine("Wrote " + f);
            var pics = new List<Tuple<string, byte[], int, int>>();
            string png = Environment.GetEnvironmentVariable("TOPDISK_TEST_PNG");
            if (!string.IsNullOrEmpty(png)) pics.Add(Tuple.Create("Folder map (test picture)", File.ReadAllBytes(png), 400, 250));
            XlsxReport.Write(m, b + ".xlsx", pics);
            Console.WriteLine("Wrote " + b + ".xlsx");
            return 0;
        }

        private static void Dump(FolderNode n, int depth, int maxDepth)
        {
            Console.WriteLine("{0}{1}  {2} ({3} files, direct {4})", new string(' ', depth * 2), n.DisplayName, n.Size, n.FileCount, n.DirectSize);
            if (n.Children == null || depth >= maxDepth) return;
            foreach (var c in n.Children) Dump(c, depth + 1, maxDepth);
        }
    }
}
