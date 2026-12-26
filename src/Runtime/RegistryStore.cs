using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MSCLoader;

namespace ComputerAPI
{
    /// <summary>
    /// Stores installed OS package IDs, default OS ID, and optional autorun flag (false by default).
    /// </summary>
    internal sealed class RegistryStore
    {
        private readonly string _filePath;
        private readonly HashSet<string> _installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public string DefaultOsId { get; private set; }
        public bool Autorun { get; private set; } // Strictly false by default!

        public RegistryStore(string dataDir)
        {
            Directory.CreateDirectory(dataDir);
            _filePath = Path.Combine(dataDir, "registry.txt");
            Load();
        }

        public bool IsInstalled(string osId)
        {
            if (string.IsNullOrEmpty(osId)) return false;
            return _installed.Contains(osId.ToLowerInvariant());
        }

        public string[] GetInstalledIds()
        {
            string[] arr = new string[_installed.Count];
            _installed.CopyTo(arr);
            Array.Sort(arr, StringComparer.OrdinalIgnoreCase);
            return arr;
        }

        public void Install(string osId)
        {
            if (string.IsNullOrEmpty(osId)) return;
            string id = osId.ToLowerInvariant();
            _installed.Add(id);
            if (string.IsNullOrEmpty(DefaultOsId))
            {
                DefaultOsId = id;
            }
            Save();
        }

        public bool Uninstall(string osId)
        {
            if (string.IsNullOrEmpty(osId)) return false;
            string id = osId.ToLowerInvariant();
            bool removed = _installed.Remove(id);
            if (removed && string.Equals(DefaultOsId, id, StringComparison.OrdinalIgnoreCase))
            {
                string[] rest = GetInstalledIds();
                DefaultOsId = rest.Length > 0 ? rest[0] : null;
            }
            if (removed) Save();
            return removed;
        }

        public void SetDefault(string osId)
        {
            DefaultOsId = string.IsNullOrEmpty(osId) ? null : osId.ToLowerInvariant();
            Save();
        }

        public void SetAutorun(bool enabled)
        {
            Autorun = enabled;
            Save();
        }

        private void Load()
        {
            _installed.Clear();
            DefaultOsId = null;
            Autorun = false;

            if (!File.Exists(_filePath)) return;
            try
            {
                string[] lines = File.ReadAllLines(_filePath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;

                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string val = line.Substring(eq + 1).Trim();

                    if (key == "default")
                    {
                        DefaultOsId = val.Length > 0 ? val.ToLowerInvariant() : null;
                    }
                    else if (key == "autorun")
                    {
                        Autorun = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase) || val == "1";
                    }
                    else if (key == "installed")
                    {
                        string[] parts = val.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int p = 0; p < parts.Length; p++)
                        {
                            string id = parts[p].Trim().ToLowerInvariant();
                            if (id.Length > 0) _installed.Add(id);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ModConsole.Error("[ComputerAPI] Failed to read registry.txt: " + ex.Message);
            }
        }

        private void Save()
        {
            try
            {
                string[] ids = GetInstalledIds();
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# ComputerAPI OS registry");
                sb.AppendLine("default=" + (DefaultOsId ?? string.Empty));
                sb.AppendLine("autorun=" + (Autorun ? "true" : "false"));
                sb.AppendLine("installed=" + string.Join(",", ids));
                File.WriteAllText(_filePath, sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                ModConsole.Error("[ComputerAPI] Failed to write registry.txt: " + ex.Message);
            }
        }
    }
}
