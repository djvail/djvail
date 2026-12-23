using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using VailITQuickDeploy.Core.Crypto;

namespace VailITQuickDeploy.Core.Config
{
    /// <summary>Reads and writes configuration files: plain JSON, or encrypted .vqd.</summary>
    public static class ConfigStore
    {
        public static string ToJson(DeployConfig config) { return Json.Serialize(config); }

        public static DeployConfig FromJson(string json)
        {
            return Normalize(Json.Deserialize<DeployConfig>(json) ?? new DeployConfig());
        }

        public static DeployConfig Load(string path, string password)
        {
            byte[] data = File.ReadAllBytes(path);
            if (!VaultCrypto.LooksEncrypted(data))
                throw new InvalidDataException(path + " is not an encrypted configuration. Use 'config import' to encrypt a JSON file.");
            return FromJson(VaultCrypto.DecryptString(data, password));
        }

        public static void Save(DeployConfig config, string path, string password)
        {
            WriteAtomic(path, VaultCrypto.EncryptString(ToJson(config), password));
        }

        /// <summary>Write to a temporary file then swap it in, so a reader never sees half a file.</summary>
        public static void WriteAtomic(string path, byte[] data)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            string temp = path + ".tmp";
            File.WriteAllBytes(temp, data);
            // .NET Framework has no File.Move(source, dest, overwrite: true), so call the Windows API it uses.
            bool moved;
            try { moved = MoveFileEx(temp, path, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH); }
            catch (Exception ex) when (ex is DllNotFoundException || ex is EntryPointNotFoundException)
            {
                File.Delete(path); File.Move(temp, path); return;   // not Windows (e.g. the Mono smoke test)
            }
            if (!moved)
                throw new IOException("Could not replace " + path + ": " + new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
        }

        private const int MOVEFILE_REPLACE_EXISTING = 0x1, MOVEFILE_WRITE_THROUGH = 0x8;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

        /// <summary>Older or hand-written files may leave sections out; fill them in.</summary>
        private static DeployConfig Normalize(DeployConfig c)
        {
            if (c.Jobs == null) c.Jobs = new List<DeployJob>();
            if (c.NetworkInfo == null) c.NetworkInfo = new NetworkInfoSettings();
            foreach (var j in c.Jobs)
            {
                if (string.IsNullOrWhiteSpace(j.Id)) j.Id = Guid.NewGuid().ToString("N").Substring(0, 12);
                if (j.Schedule == null) j.Schedule = new JobSchedule();
                if (j.RunAs == null) j.RunAs = new RunAsAccount();
                if (j.Script == null) j.Script = new ScriptStep();
                if (j.Sql == null) j.Sql = new SqlStep();
            }
            return c;
        }
    }
}
