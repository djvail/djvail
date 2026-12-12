using System;
using System.Collections.Generic;
using VailITTopDisk.Scanning;

namespace VailITTopDisk.Core
{
    /// <summary>
    /// A made-up but realistic Windows PC, for trying the app and the reports without scanning
    /// (Help > Load demo data) and for the sample reports. Every name here is fictional.
    /// </summary>
    public static class DemoData
    {
        private const long KB = 1024, MB = KB * 1024, GB = MB * 1024;

        private sealed class Ctx
        {
            public ScanBuilder B;
            public Random R;
            public DateTime Now;
        }

        public static ScanResult Create()
        {
            var opts = new ScanOptions { TopCount = 1000, MapDetailBytes = 10 * MB, IncludeHidden = true, IncludeSystem = true };
            opts.Targets.Add("C:\\");
            var c = new Ctx { B = new ScanBuilder(opts), R = new Random(20261212), Now = DateTime.Now };
            var root = c.B.CreateRoot("C:\\", '\\');

            F(c, root, "pagefile.sys", 16 * GB, 0, FileAttr.Hidden | FileAttr.System);
            F(c, root, "hiberfil.sys", (long)(12.7 * GB), 0, FileAttr.Hidden | FileAttr.System);
            F(c, root, "swapfile.sys", 256 * MB, 0, FileAttr.Hidden | FileAttr.System);
            F(c, root, "DumpStack.log.tmp", 8 * KB, 0, FileAttr.Hidden | FileAttr.System);

            D(c, root, "Windows", w =>
            {
                D(c, w, "WinSxS", x => { Many(c, x, "amd64_component_", "dll", 2600, 8 * KB, 40 * MB, 900); Many(c, x, "manifest_", "manifest", 1200, 1 * KB, 60 * KB, 900); });
                D(c, w, "System32", x =>
                {
                    Many(c, x, "sys_", "dll", 1800, 20 * KB, 30 * MB, 400);
                    D(c, x, "DriverStore", y => { D(c, y, "FileRepository", z => Many(c, z, "driver_", "sys", 700, 50 * KB, 90 * MB, 600)); });
                    F(c, x, "MRT.exe", 132 * MB, 20, 0);
                });
                D(c, w, "Installer", x =>
                {
                    for (int i = 0; i < 46; i++) F(c, x, Hex(c) + ".msi", Between(c, 8 * MB, 420 * MB), c.R.Next(30, 1400), FileAttr.Hidden);
                    for (int i = 0; i < 30; i++) F(c, x, Hex(c) + ".msp", Between(c, 20 * MB, 600 * MB), c.R.Next(30, 900), FileAttr.Hidden);
                });
                D(c, w, "SoftwareDistribution", x => D(c, x, "Download", y =>
                {
                    F(c, y, "Windows11.0-KB5048667-x64.msu", (long)(3.4 * GB), 18, 0);
                    F(c, y, "Windows11.0-KB5046617-x64.esd", (long)(1.8 * GB), 48, 0);
                    Many(c, y, "express_", "cab", 60, 2 * MB, 120 * MB, 60);
                }));
                D(c, w, "Logs", x => D(c, x, "CBS", y => { F(c, y, "CBS.log", 920 * MB, 1, 0); F(c, y, "CbsPersist_20261102.cab", 64 * MB, 40, 0); }));
                D(c, w, "Temp", x => Many(c, x, "tmp", "tmp", 140, 4 * KB, 80 * MB, 120));
                D(c, w, "Fonts", x => Many(c, x, "font_", "ttf", 600, 40 * KB, 22 * MB, 1500));
                D(c, w, "assembly", x => Many(c, x, "NativeImage_", "dll", 900, 30 * KB, 26 * MB, 700));
                F(c, w, "MEMORY.DMP", (long)(2.1 * GB), 64, 0);
            });

            D(c, root, "Program Files", pf =>
            {
                D(c, pf, "Contoso Studio", x =>
                {
                    F(c, x, "ContosoStudio.exe", 312 * MB, 35, 0);
                    D(c, x, "Plugins", y => Many(c, y, "plugin_", "dll", 220, 200 * KB, 90 * MB, 35));
                    D(c, x, "Content", y => Many(c, y, "library_", "pak", 18, 120 * MB, 900 * MB, 35));
                });
                D(c, pf, "Fabrikam CAD 2026", x =>
                {
                    Many(c, x, "fcad_", "dll", 340, 100 * KB, 60 * MB, 120);
                    D(c, x, "Samples", y => Many(c, y, "assembly_", "dwg", 120, 4 * MB, 80 * MB, 200));
                });
                D(c, pf, "Microsoft Office", x => D(c, x, "root", y => Many(c, y, "office_", "dll", 900, 50 * KB, 70 * MB, 90)));
                D(c, pf, "WindowsApps", x => Many(c, x, "package_", "msix", 140, 2 * MB, 350 * MB, 200));
                D(c, pf, "Common Files", x => Many(c, x, "shared_", "dll", 400, 20 * KB, 20 * MB, 500));
            });

            D(c, root, "Program Files (x86)", pf => D(c, pf, "GameHub", gh =>
            {
                F(c, gh, "GameHub.exe", 4 * MB, 3, 0);
                D(c, gh, "library", lib => D(c, lib, "common", common =>
                {
                    D(c, common, "Northwind Racing", g =>
                    {
                        for (int i = 1; i <= 9; i++) F(c, g, "content" + i.ToString("00") + ".pak", Between(c, 2 * GB, 7 * GB), 26, 0);
                        Many(c, g, "shader_cache_", "bin", 300, 1 * MB, 30 * MB, 4);
                    });
                    D(c, common, "Skyline Odyssey", g =>
                    {
                        F(c, g, "world.pak", (long)(18.4 * GB), 90, 0);
                        F(c, g, "audio.pak", (long)(6.2 * GB), 90, 0);
                        F(c, g, "movies.pak", (long)(4.9 * GB), 90, 0);
                        Many(c, g, "patch_", "pak", 12, 100 * MB, 900 * MB, 30);
                    });
                }));
            }));

            D(c, root, "ProgramData", pd =>
            {
                D(c, pd, "Package Cache", x => Many(c, x, "setup_", "exe", 120, 1 * MB, 180 * MB, 500));
                D(c, pd, "Microsoft", x => D(c, x, "Windows Defender", y => D(c, y, "Definition Updates", z => Many(c, z, "mpavbase_", "vdm", 8, 40 * MB, 180 * MB, 3))));
                D(c, pd, "Fabrikam", x => D(c, x, "Logs", y => Many(c, y, "fabrikam_", "log", 90, 1 * MB, 140 * MB, 200)));
            });

            D(c, root, "Users", users =>
            {
                D(c, users, "Demo", u =>
                {
                    D(c, u, "Videos", v =>
                    {
                        D(c, v, "Family 4K", x =>
                        {
                            string[] names = { "Beach week 2026.mkv", "Wedding ceremony.mp4", "Graduation.mp4", "Lake house drone.mov", "Birthday party.mp4", "Christmas morning.mkv" };
                            foreach (var n in names) F(c, x, n, Between(c, 3 * GB, 12 * GB), c.R.Next(30, 700), 0);
                        });
                        D(c, v, "Screen recordings", x => Many(c, x, "Recording ", "mp4", 40, 60 * MB, 1400 * MB, 300));
                        F(c, v, "Old camcorder tapes.avi", (long)(9.3 * GB), 2900, 0);
                    });
                    D(c, u, "Downloads", d =>
                    {
                        F(c, d, "Win11_24H2_English_x64.iso", (long)(5.8 * GB), 410, 0);
                        F(c, d, "linux-desktop-24.04-amd64.iso", (long)(6.1 * GB), 230, 0);
                        F(c, d, "ContosoStudio_Setup_2026.exe", (long)(2.4 * GB), 36, 0);
                        F(c, d, "Project photos (backup).zip", (long)(7.7 * GB), 160, 0);
                        F(c, d, "drivers_bundle.7z", (long)(1.1 * GB), 520, 0);
                        Many(c, d, "invoice_", "pdf", 80, 60 * KB, 4 * MB, 600);
                        Many(c, d, "setup_", "msi", 25, 5 * MB, 300 * MB, 800);
                        F(c, d, "big-download.crdownload", (long)(1.6 * GB), 75, 0);
                    });
                    D(c, u, "Pictures", p =>
                    {
                        D(c, p, "Camera Roll", x => Many(c, x, "IMG_", "jpg", 4200, 2 * MB, 9 * MB, 1500));
                        D(c, p, "RAW 2025", x => Many(c, x, "DSC0", "nef", 900, 22 * MB, 48 * MB, 400));
                        D(c, p, "Edits", x => Many(c, x, "edit_", "psd", 40, 80 * MB, 1200 * MB, 300));
                    });
                    D(c, u, "Music", m => Many(c, m, "track_", "flac", 1100, 15 * MB, 60 * MB, 2000));
                    D(c, u, "Documents", doc =>
                    {
                        Many(c, doc, "report_", "docx", 300, 30 * KB, 12 * MB, 1000);
                        Many(c, doc, "budget_", "xlsx", 120, 20 * KB, 30 * MB, 1000);
                        D(c, doc, "Virtual Machines", vm =>
                        {
                            F(c, vm, "Test Server 2025.vhdx", (long)(42.6 * GB), 95, 0);
                            F(c, vm, "Old Windows 10.vhdx", (long)(28.1 * GB), 840, 0);
                        });
                        D(c, doc, "Backups", b => { F(c, b, "Phone backup 2025.bak", (long)(14.2 * GB), 300, 0); F(c, b, "Accounts.accdb", 860 * MB, 12, 0); });
                    });
                    D(c, u, "AppData", ad =>
                    {
                        D(c, ad, "Local", l =>
                        {
                            D(c, l, "Docker", x => D(c, x, "wsl", y => F(c, y, "docker_data.vhdx", (long)(38.4 * GB), 2, 0)));
                            D(c, l, "Microsoft", x =>
                            {
                                D(c, x, "Outlook", y => F(c, y, "demo@example.com.ost", (long)(8.6 * GB), 0, 0));
                                D(c, x, "Edge", y => D(c, y, "User Data", z => Many(c, z, "cache_", "cache", 2400, 4 * KB, 4 * MB, 30)));
                                D(c, x, "Teams", y => Many(c, y, "teams_", "log", 60, 1 * MB, 40 * MB, 60));
                            });
                            D(c, l, "Temp", x =>
                            {
                                Many(c, x, "tmp", "tmp", 900, 1 * KB, 120 * MB, 200);
                                F(c, x, "ContosoStudio_crash.dmp", (long)(3.2 * GB), 33, 0);
                                Many(c, x, "setup_log_", "log", 120, 10 * KB, 30 * MB, 300);
                            });
                            D(c, l, "Packages", x => Many(c, x, "pkg_", "dat", 500, 10 * KB, 60 * MB, 400));
                        });
                        D(c, ad, "Roaming", r => Many(c, r, "profile_", "dat", 300, 2 * KB, 25 * MB, 600));
                    });
                    D(c, u, "OneDrive", od =>
                    {
                        Many(c, od, "shared_", "pptx", 60, 2 * MB, 220 * MB, 400);
                        Many(c, od, "notes_", "one", 30, 1 * MB, 60 * MB, 100);
                    });
                });
                D(c, users, "Public", p => Many(c, p, "public_", "mp4", 6, 200 * MB, 1600 * MB, 1200));
            });

            c.B.Skip("C:\\System Volume Information", "Access denied");
            c.B.Skip("C:\\$Recycle.Bin\\S-1-5-18", "Access denied");
            c.B.Skip("C:\\Windows\\CSC", "Access denied");
            c.B.Skip("C:\\Users\\Demo\\AppData\\Local\\Microsoft\\Windows\\INetCache\\Content.IE5", "Access denied");
            c.B.CompleteFolder(root);

            var result = new ScanResult
            {
                StartedLocal = c.Now.AddMinutes(-1),
                Options = opts,
                ComputerName = "DEMO-PC",
                EngineUsed = "Standard",
                RanAsAdministrator = false,
                Duration = TimeSpan.FromSeconds(41.7),
                PeakMemoryBytes = 38 * MB,
                IsDemo = true
            };
            c.B.Finish(result, new[] { root });
            long total = 953L * GB + 870 * MB;
            result.Drives.Add(new DriveSummary
            {
                Name = "C:\\", Label = "Windows", Format = "NTFS", DriveType = "Fixed",
                TotalBytes = total, FreeBytes = total - result.BytesMatched - 21 * GB
            });
            return result;
        }

        private static void D(Ctx c, FolderNode parent, string name, Action<FolderNode> fill)
        {
            var n = c.B.CreateChild(parent, name);
            fill(n);
            c.B.CompleteFolder(n);
        }

        private static void F(Ctx c, FolderNode folder, string name, long size, int daysAgo, uint attrs)
        {
            c.B.FilesSeen++;
            string ext = FileCategories.ExtensionOf(name);
            long ft = c.Now.AddDays(-daysAgo).AddMinutes(-c.R.Next(0, 1440)).ToUniversalTime().ToFileTimeUtc();
            c.B.AddFile(folder, name, ext, size, ft, attrs | FileAttr.Archive);
        }

        private static void Many(Ctx c, FolderNode folder, string prefix, string ext, int count, long min, long max, int maxDaysAgo)
        {
            for (int i = 0; i < count; i++)
                F(c, folder, prefix + (i + 1).ToString("0000") + "." + ext, Between(c, min, max), c.R.Next(0, maxDaysAgo), 0);
        }

        /// <summary>Log-uniform: small files are common, big ones rare - like real disks.</summary>
        private static long Between(Ctx c, long min, long max)
        {
            double a = Math.Log(min), b = Math.Log(max);
            return (long)Math.Exp(a + (b - a) * Math.Pow(c.R.NextDouble(), 1.6));
        }

        private static string Hex(Ctx c) { return c.R.Next(0x100000, 0xFFFFFF).ToString("x") + c.R.Next(0x1000, 0xFFFF).ToString("x"); }
    }
}
