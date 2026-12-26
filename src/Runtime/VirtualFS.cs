using System;
using System.IO;
using System.Text;

namespace ComputerAPI
{
    /// <summary>
    /// Sandboxed virtual filesystem per OS.
    /// Supports <c>C:\</c> (private OS directory) and <c>C:\Shared\</c> (shared across all OSes).
    /// Prevents directory traversal outside the sandbox root and enforces disk quota.
    /// </summary>
    internal sealed class VirtualFS : IVirtualFS
    {
        private readonly string _osRoot;
        private readonly string _sharedRoot;

        public long QuotaBytes { get; private set; }
        public long UsedBytes => CalculateDirectorySize(_osRoot);

        public VirtualFS(string baseDataDir, string osId, int quotaMB)
        {
            _osRoot = Path.GetFullPath(Path.Combine(Path.Combine(baseDataDir, "fs"), osId));
            _sharedRoot = Path.GetFullPath(Path.Combine(baseDataDir, "shared"));
            QuotaBytes = (long)Math.Max(1, quotaMB) * 1024L * 1024L;

            Directory.CreateDirectory(_osRoot);
            Directory.CreateDirectory(_sharedRoot);
        }

        public bool Exists(string virtualPath)
        {
            string full = ResolvePath(virtualPath);
            return File.Exists(full);
        }

        public bool DirectoryExists(string virtualPath)
        {
            string full = ResolvePath(virtualPath);
            return Directory.Exists(full);
        }

        public void CreateDirectory(string virtualPath)
        {
            string full = ResolvePath(virtualPath);
            Directory.CreateDirectory(full);
        }

        public string[] ListFiles(string virtualPath)
        {
            string full = ResolvePath(virtualPath);
            if (!Directory.Exists(full)) return new string[0];
            string[] files = Directory.GetFiles(full);
            string[] names = new string[files.Length];
            for (int i = 0; i < files.Length; i++)
            {
                names[i] = Path.GetFileName(files[i]);
            }
            return names;
        }

        public string[] ListDirectories(string virtualPath)
        {
            string full = ResolvePath(virtualPath);
            if (!Directory.Exists(full)) return new string[0];
            string[] dirs = Directory.GetDirectories(full);
            string[] names = new string[dirs.Length];
            for (int i = 0; i < dirs.Length; i++)
            {
                names[i] = Path.GetFileName(dirs[i]);
            }
            return names;
        }

        public byte[] ReadAllBytes(string virtualPath)
        {
            string full = ResolvePath(virtualPath);
            return File.ReadAllBytes(full);
        }

        public string ReadAllText(string virtualPath)
        {
            string full = ResolvePath(virtualPath);
            return File.ReadAllText(full, Encoding.UTF8);
        }

        public void WriteAllBytes(string virtualPath, byte[] data)
        {
            if (data == null) data = new byte[0];
            string full = ResolvePath(virtualPath);
            bool isShared = IsUnderRoot(full, _sharedRoot);

            if (!isShared)
            {
                long existing = File.Exists(full) ? new FileInfo(full).Length : 0L;
                long projected = UsedBytes - existing + data.Length;
                if (projected > QuotaBytes)
                {
                    throw new IOException("Disk quota exceeded (" + (QuotaBytes / (1024L * 1024L)) + " MB).");
                }
            }

            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllBytes(full, data);
        }

        public void WriteAllText(string virtualPath, string text)
        {
            WriteAllBytes(virtualPath, Encoding.UTF8.GetBytes(text ?? string.Empty));
        }

        public void Delete(string virtualPath)
        {
            string full = ResolvePath(virtualPath);
            if (File.Exists(full))
            {
                File.Delete(full);
            }
            else if (Directory.Exists(full) && !SamePath(full, _osRoot) && !SamePath(full, _sharedRoot))
            {
                Directory.Delete(full, true);
            }
        }

        private string ResolvePath(string virtualPath)
        {
            string p = (virtualPath ?? string.Empty).Replace('/', '\\').Trim();
            if (p.Length == 0 || p == "\\" || p == "C:" || p == "C:\\" || p == "c:" || p == "c:\\")
            {
                return _osRoot;
            }

            string root = _osRoot;
            string rel = p;

            if (p.StartsWith("C:\\Shared", StringComparison.OrdinalIgnoreCase) ||
                p.StartsWith("c:\\shared", StringComparison.OrdinalIgnoreCase))
            {
                root = _sharedRoot;
                rel = p.Length > 9 ? p.Substring(9) : string.Empty;
            }
            else if (p.StartsWith("Shared\\", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(p, "Shared", StringComparison.OrdinalIgnoreCase))
            {
                root = _sharedRoot;
                rel = p.Length > 6 ? p.Substring(6) : string.Empty;
            }
            else if (p.StartsWith("C:\\", StringComparison.OrdinalIgnoreCase))
            {
                rel = p.Substring(3);
            }
            else if (p.Length >= 2 && p[1] == ':')
            {
                throw new UnauthorizedAccessException("Unsupported virtual drive: " + p);
            }

            while (rel.StartsWith("\\")) rel = rel.Substring(1);
            if (rel.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                throw new UnauthorizedAccessException("Path traversal is not allowed: " + virtualPath);
            }

            string combined = Path.GetFullPath(Path.Combine(root, rel));
            if (!IsUnderRoot(combined, root))
            {
                throw new UnauthorizedAccessException("Path escapes sandbox: " + virtualPath);
            }
            return combined;
        }

        private static bool IsUnderRoot(string path, string root)
        {
            string r = root.EndsWith("\\") ? root : root + "\\";
            return SamePath(path, root) || path.StartsWith(r, StringComparison.OrdinalIgnoreCase);
        }

        private static bool SamePath(string a, string b)
        {
            return string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        private static long CalculateDirectorySize(string dir)
        {
            if (!Directory.Exists(dir)) return 0L;
            long total = 0L;
            string[] files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories);
            for (int i = 0; i < files.Length; i++)
            {
                total += new FileInfo(files[i]).Length;
            }
            return total;
        }
    }
}
