using System;
using System.Collections.Generic;

namespace VailITTopDisk.Core
{
    /// <summary>
    /// The file-type groups used for colours, the "File types" breakdown and the filter presets.
    /// The order is the colour order: eight validated, colour-blind-safe hues, then grey for Other.
    /// </summary>
    public enum FileCategory
    {
        Video = 0,
        Archives = 1,     // archives, disk images and virtual machine disks
        Images = 2,
        Programs = 3,     // programs, installers, drivers, system files
        Documents = 4,
        Audio = 5,
        Databases = 6,    // databases, mailboxes, backups
        Logs = 7,         // logs, temp files, crash dumps
        Other = 8
    }

    public sealed class CategoryInfo
    {
        public FileCategory Category { get; private set; }
        public string Name { get; private set; }
        /// <summary>Fill colour on a light background, #rrggbb.</summary>
        public string LightHex { get; private set; }
        /// <summary>Fill colour on a dark background, #rrggbb.</summary>
        public string DarkHex { get; private set; }
        /// <summary>Text colour to use on top of the fill.</summary>
        public string InkHex { get; private set; }
        public string[] Extensions { get; private set; }

        internal CategoryInfo(FileCategory c, string name, string light, string dark, string ink, string exts)
        {
            Category = c; Name = name; LightHex = light; DarkHex = dark; InkHex = ink;
            Extensions = exts.Length == 0 ? new string[0] : exts.Split(' ');
        }
    }

    public static class FileCategories
    {
        public static readonly CategoryInfo[] All =
        {
            new CategoryInfo(FileCategory.Video, "Video", "#257de0", "#338ced", "#ffffff",
                "mp4 mkv avi mov wmv flv webm m4v mpg mpeg ts m2ts mts vob 3gp f4v ogv divx"),
            new CategoryInfo(FileCategory.Archives, "Archives & disk images", "#f47230", "#e76624", "#ffffff",
                "zip rar 7z tar gz tgz bz2 xz zst cab lz lzma iso img vhd vhdx avhdx vmdk vdi qcow2 wim esd swm ova ovf dmg"),
            new CategoryInfo(FileCategory.Images, "Images", "#00b894", "#00a888", "#ffffff",
                "jpg jpeg png gif bmp tif tiff heic heif webp raw cr2 cr3 nef arw dng orf rw2 psd psb ai svg ico xcf"),
            new CategoryInfo(FileCategory.Programs, "Programs, games & system", "#f2a600", "#d28e05", "#0b0b0b",
                "exe msi msp msu msix msixbundle appx appxbundle dll sys drv ocx cpl mui efi cat pak vpk upk uasset ucas utoc forge bundle assets resource"),
            new CategoryInfo(FileCategory.Documents, "Documents", "#ee7fac", "#e24d8b", "#0b0b0b",
                "pdf doc docx docm xls xlsx xlsm xlsb ppt pptx pptm txt rtf odt ods odp csv md epub mobi one vsdx pub xps"),
            new CategoryInfo(FileCategory.Audio, "Audio", "#008a17", "#0aac23", "#ffffff",
                "mp3 wav flac aac ogg oga wma m4a m4b aiff aif opus alac mid midi"),
            new CategoryInfo(FileCategory.Databases, "Databases, mail & backups", "#6a4ce2", "#9887ef", "#ffffff",
                "mdf ndf ldf db db3 sqlite sqlite3 bak pst ost edb accdb mdb dbf vbk vib tib bkf wbcat"),
            new CategoryInfo(FileCategory.Logs, "Logs, temp & dumps", "#ec4647", "#eb6263", "#ffffff",
                "log tmp temp dmp mdmp hdmp etl evtx old cache chk crdownload part partial"),
            new CategoryInfo(FileCategory.Other, "Other", "#9c9c9c", "#6e6e6e", "#0b0b0b", "")
        };

        private static readonly Dictionary<string, FileCategory> Lookup = Build();

        private static Dictionary<string, FileCategory> Build()
        {
            var d = new Dictionary<string, FileCategory>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in All)
                foreach (var e in c.Extensions)
                    if (!d.ContainsKey(e)) d[e] = c.Category;
            return d;
        }

        /// <summary>Category of an extension given without the dot ("mp4"). Unknown -> Other.</summary>
        public static FileCategory Of(string extension)
        {
            FileCategory c;
            if (!string.IsNullOrEmpty(extension) && Lookup.TryGetValue(extension, out c)) return c;
            return FileCategory.Other;
        }

        public static CategoryInfo Info(FileCategory c) { return All[(int)c]; }

        /// <summary>Lower-case extension without the dot, or "" when the name has none.</summary>
        public static string ExtensionOf(string fileName)
        {
            int dot = fileName.LastIndexOf('.');
            if (dot <= 0 || dot == fileName.Length - 1) return "";
            int len = fileName.Length - dot - 1;
            if (len > 16) return "";   // "file.this-is-not-an-extension" - treat as none
            return fileName.Substring(dot + 1).ToLowerInvariant();
        }
    }
}
