using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Slate
{
    internal static class NativeWin32
    {
        [DllImport("dwmapi.dll")]
        internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll")]
        internal static extern bool AllowSetForegroundWindow(int dwProcessId);

        [DllImport("user32.dll")]
        internal static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        internal static extern IntPtr SendMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        internal static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        internal static extern bool IsZoomed(IntPtr hWnd);

        [StructLayout(LayoutKind.Sequential)]
        internal struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct NCCALCSIZE_PARAMS
        {
            public RECT rgrc0, rgrc1, rgrc2;
            public IntPtr lppos;
        }

        internal const int ASFW_ANY = -1;

        [StructLayout(LayoutKind.Sequential)]
        internal struct SHQUERYRBINFO
        {
            public uint cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct SHFILEOPSTRUCTW
        {
            public IntPtr hwnd;
            public uint wFunc;
            [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
            [MarshalAs(UnmanagedType.LPWStr)] public string pTo;
            public ushort fFlags;
            public bool fAnyOperationsAborted;
            public IntPtr hNameMappings;
            [MarshalAs(UnmanagedType.LPWStr)] public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHQueryRecycleBinW(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHEmptyRecycleBinW(IntPtr hwnd, string pszRootPath, uint dwFlags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern int SHFileOperationW(ref SHFILEOPSTRUCTW FileOp);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr ILCreateFromPathW(string pszPath);

        [DllImport("shell32.dll")]
        internal static extern void ILFree(IntPtr pidl);

        [DllImport("shell32.dll")]
        internal static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, IntPtr apidl, uint dwFlags);

        [StructLayout(LayoutKind.Sequential)]
        internal struct FILETIME
        {
            public uint dwLowDateTime;
            public uint dwHighDateTime;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct WIN32_FIND_DATAW
        {
            public uint dwFileAttributes;
            public FILETIME ftCreationTime;
            public FILETIME ftLastAccessTime;
            public FILETIME ftLastWriteTime;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string cAlternateFileName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr FindFirstFileExW(
            string lpFileName,
            int fInfoLevelId,
            out WIN32_FIND_DATAW lpFindFileData,
            int fSearchOp,
            IntPtr lpSearchFilter,
            int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATAW lpFindFileData);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern bool FindClose(IntPtr hFindFile);

        internal static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        internal const int FindExInfoBasic = 1;
        internal const int FindExSearchNameMatch = 0;
        internal const int FIND_FIRST_EX_LARGE_FETCH = 2;

        internal const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
        internal const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;

        internal const uint FO_DELETE = 0x0003;
        internal const ushort FOF_SILENT = 0x0004;
        internal const ushort FOF_NOCONFIRMATION = 0x0010;
        internal const ushort FOF_ALLOWUNDO = 0x0040;
        internal const ushort FOF_NOERRORUI = 0x0400;

        internal const uint SHERB_NOCONFIRMATION = 0x00000001;
        internal const uint SHERB_NOPROGRESSUI = 0x00000002;
        internal const uint SHERB_NOSOUND = 0x00000004;
    }

    internal sealed class FileRecord
    {
        public string name;
        public string path;
        public long size;
        public long mtime;
        public int ageDays;
        public string category;
    }

    internal sealed class FolderNode
    {
        public string Name;
        public string Path;
        public long Size;
        public long Files;
        public long Folders;
        public long Mtime;
        public Dictionary<string, FolderNode> Children = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class CategoryResult
    {
        public string Name;
        public long Size;
        public long Count;
        public List<FileRecord> Files = new List<FileRecord>();
    }

    internal sealed class DriveScanResult
    {
        public string Drive;
        public FolderNode Root;
        public List<CategoryResult> Categories = new List<CategoryResult>();
        public List<FileRecord> Forgotten = new List<FileRecord>();
        public long ScannedAt;
        public long ElapsedMs;
        public long TotalFiles;
        public long TotalFolders;
        public long TotalBytes;
    }

    internal static class DiskEngine
    {
        private const int MaxCachedDepth = 5;
        private const int MaxQueueDepth = 4;
        private const long MinCachedFolderBytes = 256L * 1024L;
        private const long WindowsToUnixEpochTicks = 116444736000000000L;

        private static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "$Recycle.Bin", "System Volume Information", "$Windows.~BT", "$Windows.~WS"
        };

        private static readonly string[] Categories = new[]
        {
            "Videos", "Pictures", "Documents", "Installers", "Archives", "System & AppData", "Other"
        };

        private static readonly Dictionary<string, int> CategoryIndex = BuildCategoryIndex();

        private static Dictionary<string, int> BuildCategoryIndex()
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < Categories.Length; i++) d[Categories[i]] = i;
            return d;
        }

        private static readonly Dictionary<string, string> ExtToCategory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { ".mp4", "Videos" }, { ".mkv", "Videos" }, { ".avi", "Videos" }, { ".mov", "Videos" },
            { ".wmv", "Videos" }, { ".flv", "Videos" }, { ".webm", "Videos" }, { ".m4v", "Videos" },
            { ".m2ts", "Videos" }, { ".mpg", "Videos" }, { ".mpeg", "Videos" }, { ".3gp", "Videos" },

            { ".jpg", "Pictures" }, { ".jpeg", "Pictures" }, { ".png", "Pictures" }, { ".gif", "Pictures" },
            { ".webp", "Pictures" }, { ".bmp", "Pictures" }, { ".svg", "Pictures" }, { ".heic", "Pictures" },
            { ".raw", "Pictures" }, { ".cr2", "Pictures" }, { ".nef", "Pictures" }, { ".tiff", "Pictures" },
            { ".tif", "Pictures" }, { ".ico", "Pictures" }, { ".avif", "Pictures" }, { ".psd", "Pictures" },

            { ".pdf", "Documents" }, { ".doc", "Documents" }, { ".docx", "Documents" }, { ".xls", "Documents" },
            { ".xlsx", "Documents" }, { ".ppt", "Documents" }, { ".pptx", "Documents" }, { ".txt", "Documents" },
            { ".md", "Documents" }, { ".csv", "Documents" }, { ".rtf", "Documents" }, { ".odt", "Documents" },
            { ".epub", "Documents" }, { ".json", "Documents" }, { ".xml", "Documents" }, { ".yaml", "Documents" },
            { ".yml", "Documents" }, { ".log", "Documents" },

            { ".exe", "Installers" }, { ".msi", "Installers" }, { ".apk", "Installers" }, { ".msix", "Installers" },
            { ".appx", "Installers" }, { ".dmg", "Installers" }, { ".pkg", "Installers" }, { ".deb", "Installers" },
            { ".iso", "Installers" }, { ".img", "Installers" },

            { ".zip", "Archives" }, { ".rar", "Archives" }, { ".7z", "Archives" }, { ".tar", "Archives" },
            { ".gz", "Archives" }, { ".bz2", "Archives" }, { ".xz", "Archives" }, { ".zst", "Archives" },
            { ".cab", "Archives" },

            { ".sys", "System & AppData" }, { ".dll", "System & AppData" }, { ".dmp", "System & AppData" },
            { ".tmp", "System & AppData" }, { ".etl", "System & AppData" }, { ".evtx", "System & AppData" },
            { ".vhdx", "System & AppData" }, { ".vhd", "System & AppData" }
        };

        private static readonly object StateLock = new object();
        private static readonly Dictionary<string, DriveScanResult> Results = new Dictionary<string, DriveScanResult>(StringComparer.OrdinalIgnoreCase);

        private static Form _uiForm;
        private static bool _scanning;
        private static string _scanDrive = "";
        private static long _scannedFiles;
        private static long _scannedFolders;
        private static long _scannedBytes;
        private static long _elapsedMs;
        private static string _currentPath = "";
        private static string _scanError = null;

        public static void AttachUiForm(Form form)
        {
            _uiForm = form;
        }

        private static T RunOnSta<T>(Func<T> action)
        {
            var form = _uiForm;
            if (form != null && form.IsHandleCreated && !form.IsDisposed)
            {
                if (!form.InvokeRequired)
                {
                    return action();
                }
                T result = default(T);
                Exception captured = null;
                form.Invoke((Action)(() =>
                {
                    try { result = action(); }
                    catch (Exception ex) { captured = ex; }
                }));
                if (captured != null) throw captured;
                return result;
            }

            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                return action();
            }

            T staResult = default(T);
            Exception staEx = null;
            var t = new Thread(() =>
            {
                try { staResult = action(); }
                catch (Exception ex) { staEx = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (staEx != null) throw staEx;
            return staResult;
        }

        public static bool IsAdmin()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                {
                    var p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static long FileTimeToUnixSeconds(NativeWin32.FILETIME ft)
        {
            long ticks = ((long)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime;
            long unix = (ticks - WindowsToUnixEpochTicks) / 10000000L;
            return unix > 0 ? unix : 0;
        }

        private static long NowUnixSeconds()
        {
            return (DateTime.UtcNow.Ticks - 621355968000000000L) / 10000000L;
        }

        private static string ToWin32SearchPattern(string dirPath)
        {
            string clean = dirPath.TrimEnd('\\');
            if (clean.Length == 2 && clean[1] == ':') clean += "\\";
            else clean += "\\";

            if (clean.StartsWith(@"\\?\")) return clean + "*";
            if (clean.StartsWith(@"\\")) return @"\\?\UNC\" + clean.Substring(2) + "*";
            return @"\\?\" + clean + "*";
        }

        private static string JoinPath(string dirPath, string name)
        {
            return dirPath.EndsWith("\\") ? (dirPath + name) : (dirPath + "\\" + name);
        }

        public static Dictionary<string, object> QueryRecycleBin(string root = null)
        {
            var info = new NativeWin32.SHQUERYRBINFO();
            info.cbSize = (uint)Marshal.SizeOf(typeof(NativeWin32.SHQUERYRBINFO));
            int hr = NativeWin32.SHQueryRecycleBinW(root, ref info);
            if (hr != 0)
            {
                return new Dictionary<string, object> { { "size", 0L }, { "items", 0L } };
            }
            return new Dictionary<string, object>
            {
                { "size", Math.Max(0L, info.i64Size) },
                { "items", Math.Max(0L, info.i64NumItems) }
            };
        }

        public static Dictionary<string, object> EmptyTrash()
        {
            return RunOnSta(() =>
            {
                IntPtr hwnd = (_uiForm != null && _uiForm.IsHandleCreated) ? _uiForm.Handle : IntPtr.Zero;
                uint flags = NativeWin32.SHERB_NOCONFIRMATION | NativeWin32.SHERB_NOPROGRESSUI | NativeWin32.SHERB_NOSOUND;
                int hr = NativeWin32.SHEmptyRecycleBinW(hwnd, null, flags);
                var rb = QueryRecycleBin(null);
                var drives = GetDrives();
                if (hr == 0 || ((long)rb["items"] == 0 && (long)rb["size"] == 0))
                {
                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "message", "Recycle Bin emptied." },
                        { "recycleBin", rb },
                        { "drives", drives["drives"] }
                    };
                }
                return new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", "Could not empty Recycle Bin (code 0x" + hr.ToString("X") + ")." },
                    { "recycleBin", rb },
                    { "drives", drives["drives"] }
                };
            });
        }

        public static Dictionary<string, object> MoveToTrash(string targetPath)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
                return new Dictionary<string, object> { { "ok", false }, { "error", "Missing path." } };

            string norm;
            try { norm = Path.GetFullPath(targetPath); }
            catch (Exception ex) { return new Dictionary<string, object> { { "ok", false }, { "error", "Invalid path: " + ex.Message } }; }

            string root = Path.GetPathRoot(norm);
            if (!string.IsNullOrEmpty(root) && norm.TrimEnd('\\').Equals(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                return new Dictionary<string, object> { { "ok", false }, { "error", "Cannot move a drive root to the Recycle Bin." } };
            }
            norm = norm.TrimEnd('\\');

            bool isDir = Directory.Exists(norm);
            bool isFile = !isDir && File.Exists(norm);
            if (!isDir && !isFile)
                return new Dictionary<string, object> { { "ok", false }, { "error", "Path no longer exists." } };

            long knownSize = 0;
            long knownFiles = 0;
            long knownFolders = 0;
            int fileCatIdx = -1;
            long[] folderCatSizes = null;
            long[] folderCatCounts = null;

            if (isFile)
            {
                try
                {
                    var fi = new FileInfo(norm);
                    knownSize = fi.Length;
                    knownFiles = 1;
                    fileCatIdx = ClassifyFileIndex(norm, fi.Name);
                }
                catch { }
            }
            else
            {
                folderCatSizes = new long[Categories.Length];
                folderCatCounts = new long[Categories.Length];
                long dummyMtime;
                QuickFolderBreakdownWin32(norm, out knownSize, out knownFiles, out knownFolders, out dummyMtime, folderCatSizes, folderCatCounts);
            }

            return RunOnSta(() =>
            {
                string errMsg = null;
                bool deleted = false;

                try
                {
                    if (isDir)
                    {
                        FileSystem.DeleteDirectory(norm, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    }
                    else
                    {
                        FileSystem.DeleteFile(norm, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    }
                    deleted = !File.Exists(norm) && !Directory.Exists(norm);
                }
                catch (OperationCanceledException)
                {
                    errMsg = "Move to Recycle Bin was cancelled.";
                }
                catch (Exception ex)
                {
                    errMsg = ex.Message;
                }

                if (!deleted && errMsg == null)
                {
                    // Secondary attempt with SHFileOperationW on UI HWND
                    IntPtr hwnd = (_uiForm != null && _uiForm.IsHandleCreated) ? _uiForm.Handle : IntPtr.Zero;
                    var op = new NativeWin32.SHFILEOPSTRUCTW
                    {
                        hwnd = hwnd,
                        wFunc = NativeWin32.FO_DELETE,
                        pFrom = norm + "\0\0",
                        pTo = null,
                        fFlags = NativeWin32.FOF_ALLOWUNDO | NativeWin32.FOF_NOCONFIRMATION | NativeWin32.FOF_NOERRORUI,
                        fAnyOperationsAborted = false
                    };
                    int res = NativeWin32.SHFileOperationW(ref op);
                    deleted = (res == 0 && !op.fAnyOperationsAborted) || (!File.Exists(norm) && !Directory.Exists(norm));
                    if (!deleted)
                    {
                        errMsg = op.fAnyOperationsAborted
                            ? "Move to Recycle Bin was cancelled."
                            : "Could not move to Recycle Bin (code 0x" + res.ToString("X") + "). File may be in use or protected by Windows.";
                    }
                }

                if (deleted)
                {
                    string driveKey = NormalizeDriveKey(Path.GetPathRoot(norm));
                    RemovePathFromCache(norm, isDir, knownSize, knownFiles, knownFolders, fileCatIdx, folderCatSizes, folderCatCounts);
                    var rb = QueryRecycleBin(null);
                    var drives = GetDrives();
                    var summary = GetSummary(driveKey);
                    return new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "message", "Moved to Recycle Bin." },
                        { "path", norm },
                        { "drive", driveKey },
                        { "recycleBin", rb },
                        { "drives", drives["drives"] },
                        { "summary", summary }
                    };
                }

                return new Dictionary<string, object>
                {
                    { "ok", false },
                    { "error", errMsg ?? "Move to Recycle Bin failed." }
                };
            });
        }

        public static Dictionary<string, object> GetDrives()
        {
            var list = new List<Dictionary<string, object>>();
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable && d.DriveType != DriveType.Ram) continue;
                    long total = d.TotalSize;
                    if (total <= 0) continue;
                    long free = d.TotalFreeSpace;
                    long used = Math.Max(0L, total - free);
                    string letter = d.Name.TrimEnd('\\');
                    string label = string.IsNullOrEmpty(d.VolumeLabel) ? (d.DriveType == DriveType.Fixed ? "Local Disk" : "Removable") : d.VolumeLabel;
                    list.Add(new Dictionary<string, object>
                    {
                        { "letter", letter },
                        { "root", d.Name },
                        { "label", label },
                        { "fs", d.DriveFormat },
                        { "total", total },
                        { "used", used },
                        { "free", free },
                        { "usedPct", Math.Round((used * 100.0) / total, 1) },
                        { "recycleBin", QueryRecycleBin(d.Name) }
                    });
                }
                catch { }
            }

            return new Dictionary<string, object>
            {
                { "drives", list },
                { "recycleBin", QueryRecycleBin(null) },
                { "isAdmin", IsAdmin() }
            };
        }

        private static int ClassifyFileIndex(string fullPath, string name)
        {
            int dot = name.LastIndexOf('.');
            if (dot >= 0 && dot < name.Length - 1)
            {
                string ext = name.Substring(dot);
                string cat;
                if (ExtToCategory.TryGetValue(ext, out cat))
                {
                    return CategoryIndex[cat];
                }
            }

            if (fullPath.IndexOf("\\windows\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fullPath.IndexOf("\\appdata\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                fullPath.IndexOf("\\programdata\\", StringComparison.OrdinalIgnoreCase) >= 0 ||
                name.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("swapfile.sys", StringComparison.OrdinalIgnoreCase))
            {
                return 5; // System & AppData
            }
            return 6; // Other
        }

        private static string NormalizeDriveKey(string drive)
        {
            string d = (drive ?? "C:").Trim().TrimEnd('\\').ToUpperInvariant();
            if (!d.EndsWith(":")) d += ":";
            return d;
        }

        public static Dictionary<string, object> StartScan(string drive)
        {
            string dk = NormalizeDriveKey(drive);
            lock (StateLock)
            {
                if (_scanning)
                {
                    return new Dictionary<string, object> { { "started", false }, { "status", GetScanStatusInternal() } };
                }
                _scanning = true;
                _scanDrive = dk;
                _scannedFiles = 0;
                _scannedFolders = 0;
                _scannedBytes = 0;
                _elapsedMs = 0;
                _currentPath = dk + "\\";
                _scanError = null;
            }

            Task.Run(() => RunDriveScan(dk));
            return new Dictionary<string, object> { { "started", true }, { "drive", dk } };
        }

        public static void RunDriveScanSync(string drive)
        {
            string dk = NormalizeDriveKey(drive);
            lock (StateLock)
            {
                _scanning = true;
                _scanDrive = dk;
                _scannedFiles = 0;
                _scannedFolders = 0;
                _scannedBytes = 0;
                _elapsedMs = 0;
                _currentPath = dk + "\\";
                _scanError = null;
            }
            RunDriveScan(dk);
        }

        private static Dictionary<string, object> GetScanStatusInternal()
        {
            return new Dictionary<string, object>
            {
                { "scanning", _scanning },
                { "drive", _scanDrive },
                { "scannedFiles", _scannedFiles },
                { "scannedFolders", _scannedFolders },
                { "scannedBytes", _scannedBytes },
                { "elapsedMs", _elapsedMs },
                { "currentPath", _currentPath },
                { "error", _scanError }
            };
        }

        public static Dictionary<string, object> GetScanStatus()
        {
            lock (StateLock) return GetScanStatusInternal();
        }

        private sealed class TopTracker
        {
            private readonly int _limit;
            public readonly List<FileRecord> Items = new List<FileRecord>();
            private long _minSize = -1;
            private int _minIdx = -1;

            public TopTracker(int limit) { _limit = limit; }

            public bool CanAccept(long size)
            {
                return Items.Count < _limit || size > _minSize;
            }

            public void Add(FileRecord rec)
            {
                if (Items.Count < _limit)
                {
                    Items.Add(rec);
                    if (Items.Count == _limit) RecomputeMin();
                }
                else if (rec.size > _minSize)
                {
                    Items[_minIdx] = rec;
                    RecomputeMin();
                }
            }

            private void RecomputeMin()
            {
                long m = long.MaxValue;
                int idx = 0;
                for (int i = 0; i < Items.Count; i++)
                {
                    if (Items[i].size < m) { m = Items[i].size; idx = i; }
                }
                _minSize = m;
                _minIdx = idx;
            }
        }

        private sealed class WorkerStats
        {
            public long[] CatSizes = new long[Categories.Length];
            public long[] CatCounts = new long[Categories.Length];
            public TopTracker[] CatTop;
            public TopTracker Forgotten = new TopTracker(250);

            public WorkerStats()
            {
                CatTop = new TopTracker[Categories.Length];
                for (int i = 0; i < Categories.Length; i++) CatTop[i] = new TopTracker(150);
            }
        }

        private sealed class TreeBuildNode
        {
            public string Name;
            public string Path;
            public long DirectSize;
            public long DirectFiles;
            public long DirectFolders;
            public long Mtime;
            public int Depth;
            public List<TreeBuildNode> Children;
        }

        private static void RecordFile(
            string fullPath, string name, long fsize, long fmtime, long nowUnix, WorkerStats ws)
        {
            int ci = ClassifyFileIndex(fullPath, name);
            ws.CatSizes[ci] += fsize;
            ws.CatCounts[ci] += 1;

            bool needsCat = ws.CatTop[ci].CanAccept(fsize);
            int ageDays = (int)Math.Max(0L, (nowUnix - fmtime) / 86400L);
            bool isForgotten = fsize >= 500L * 1024 * 1024 || (fsize >= 50L * 1024 * 1024 && ageDays >= 180);
            bool needsForg = isForgotten && ws.Forgotten.CanAccept(fsize);

            if (needsCat || needsForg)
            {
                var rec = new FileRecord
                {
                    name = name,
                    path = fullPath,
                    size = fsize,
                    mtime = fmtime,
                    ageDays = ageDays,
                    category = Categories[ci]
                };
                if (needsCat) ws.CatTop[ci].Add(rec);
                if (needsForg) ws.Forgotten.Add(rec);
            }
        }

        private static void ScanDeepSubtreeIterative(
            TreeBuildNode parentNode, long nowUnix, Stopwatch sw, WorkerStats ws,
            ref long localFiles, ref long localFolders, ref long localBytes)
        {
            var stack = new Stack<string>();
            stack.Push(parentNode.Path);

            long subSize = 0;
            long subFiles = 0;
            long subFolders = 0;
            long maxMtime = parentNode.Mtime;

            while (stack.Count > 0)
            {
                string dirPath = stack.Pop();
                NativeWin32.WIN32_FIND_DATAW fd;
                IntPtr handle = NativeWin32.FindFirstFileExW(
                    ToWin32SearchPattern(dirPath),
                    NativeWin32.FindExInfoBasic,
                    out fd,
                    NativeWin32.FindExSearchNameMatch,
                    IntPtr.Zero,
                    NativeWin32.FIND_FIRST_EX_LARGE_FETCH);

                if (handle == NativeWin32.INVALID_HANDLE_VALUE) continue;

                try
                {
                    do
                    {
                        string name = fd.cFileName;
                        if (name == "." || name == "..") continue;

                        uint attrs = fd.dwFileAttributes;
                        if ((attrs & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            if ((attrs & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;
                            if (SkipDirs.Contains(name)) continue;

                            subFolders++;
                            localFolders++;
                            long mt = FileTimeToUnixSeconds(fd.ftLastWriteTime);
                            if (mt > maxMtime) maxMtime = mt;
                            stack.Push(JoinPath(dirPath, name));
                        }
                        else
                        {
                            long fsize = ((long)fd.nFileSizeHigh << 32) | (uint)fd.nFileSizeLow;
                            long fmtime = FileTimeToUnixSeconds(fd.ftLastWriteTime);
                            subSize += fsize;
                            subFiles++;
                            if (fmtime > maxMtime) maxMtime = fmtime;

                            localFiles++;
                            localBytes += fsize;

                            RecordFile(JoinPath(dirPath, name), name, fsize, fmtime, nowUnix, ws);
                        }
                    }
                    while (NativeWin32.FindNextFileW(handle, out fd));
                }
                finally
                {
                    NativeWin32.FindClose(handle);
                }

                if (localFiles + localFolders >= 6000)
                {
                    Interlocked.Add(ref _scannedFiles, localFiles);
                    Interlocked.Add(ref _scannedFolders, localFolders);
                    Interlocked.Add(ref _scannedBytes, localBytes);
                    _elapsedMs = sw.ElapsedMilliseconds;
                    _currentPath = dirPath;
                    localFiles = 0; localFolders = 0; localBytes = 0;
                }
            }

            parentNode.DirectSize += subSize;
            parentNode.DirectFiles += subFiles;
            parentNode.DirectFolders += subFolders;
            parentNode.Mtime = maxMtime;
        }

        private static FolderNode FinalizeTree(TreeBuildNode b, out long outSize, out long outFiles, out long outFolders, out long outMtime)
        {
            long totalSize = b.DirectSize;
            long totalFiles = b.DirectFiles;
            long totalFolders = b.DirectFolders;
            long maxMtime = b.Mtime;

            Dictionary<string, FolderNode> childrenOut = null;
            if (b.Children != null && b.Children.Count > 0)
            {
                childrenOut = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < b.Children.Count; i++)
                {
                    long cs, cf, cfo, cm;
                    var childNode = FinalizeTree(b.Children[i], out cs, out cf, out cfo, out cm);
                    totalSize += cs;
                    totalFiles += cf;
                    totalFolders += 1 + cfo;
                    if (cm > maxMtime) maxMtime = cm;

                    if (b.Depth < 2 || cs >= MinCachedFolderBytes)
                    {
                        childrenOut[childNode.Name] = childNode;
                    }
                }
            }

            outSize = totalSize;
            outFiles = totalFiles;
            outFolders = totalFolders;
            outMtime = maxMtime;

            return new FolderNode
            {
                Name = b.Name,
                Path = b.Path,
                Size = totalSize,
                Files = totalFiles,
                Folders = totalFolders,
                Mtime = maxMtime,
                Children = childrenOut ?? new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase)
            };
        }

        private static void RunDriveScan(string driveKey)
        {
            string rootPath = driveKey + "\\";
            var sw = Stopwatch.StartNew();
            long nowUnix = NowUnixSeconds();

            if (!Directory.Exists(rootPath))
            {
                lock (StateLock) { _scanning = false; _scanError = "Drive " + driveKey + " not found."; }
                return;
            }

            var rootBuild = new TreeBuildNode
            {
                Name = driveKey,
                Path = rootPath,
                Depth = 0,
                Children = new List<TreeBuildNode>()
            };

            var queue = new ConcurrentQueue<TreeBuildNode>();
            queue.Enqueue(rootBuild);

            int workerCount = Math.Min(12, Math.Max(4, Environment.ProcessorCount));
            long activeWorkers = 0;
            long pendingItems = 1;
            var workerResults = new ConcurrentBag<WorkerStats>();
            var doneEvent = new ManualResetEventSlim(false);

            var tasks = new Task[workerCount];
            for (int w = 0; w < workerCount; w++)
            {
                tasks[w] = Task.Run(() =>
                {
                    var ws = new WorkerStats();
                    long localFiles = 0, localFolders = 0, localBytes = 0;

                    while (true)
                    {
                        TreeBuildNode node;
                        if (queue.TryDequeue(out node))
                        {
                            Interlocked.Increment(ref activeWorkers);
                            try
                            {
                                if (node.Depth >= MaxCachedDepth)
                                {
                                    ScanDeepSubtreeIterative(node, nowUnix, sw, ws, ref localFiles, ref localFolders, ref localBytes);
                                }
                                else
                                {
                                    NativeWin32.WIN32_FIND_DATAW fd;
                                    IntPtr handle = NativeWin32.FindFirstFileExW(
                                        ToWin32SearchPattern(node.Path),
                                        NativeWin32.FindExInfoBasic,
                                        out fd,
                                        NativeWin32.FindExSearchNameMatch,
                                        IntPtr.Zero,
                                        NativeWin32.FIND_FIRST_EX_LARGE_FETCH);

                                    if (handle != NativeWin32.INVALID_HANDLE_VALUE)
                                    {
                                        List<TreeBuildNode> subNodes = null;
                                        try
                                        {
                                            do
                                            {
                                                string name = fd.cFileName;
                                                if (name == "." || name == "..") continue;

                                                uint attrs = fd.dwFileAttributes;
                                                if ((attrs & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                                                {
                                                    if ((attrs & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;
                                                    if (SkipDirs.Contains(name)) continue;

                                                    localFolders++;
                                                    var child = new TreeBuildNode
                                                    {
                                                        Name = name,
                                                        Path = JoinPath(node.Path, name),
                                                        Mtime = FileTimeToUnixSeconds(fd.ftLastWriteTime),
                                                        Depth = node.Depth + 1
                                                    };
                                                    if (subNodes == null) subNodes = new List<TreeBuildNode>();
                                                    subNodes.Add(child);
                                                }
                                                else
                                                {
                                                    long fsize = ((long)fd.nFileSizeHigh << 32) | (uint)fd.nFileSizeLow;
                                                    long fmtime = FileTimeToUnixSeconds(fd.ftLastWriteTime);
                                                    node.DirectSize += fsize;
                                                    node.DirectFiles++;
                                                    if (fmtime > node.Mtime) node.Mtime = fmtime;

                                                    localFiles++;
                                                    localBytes += fsize;

                                                    RecordFile(JoinPath(node.Path, name), name, fsize, fmtime, nowUnix, ws);
                                                }
                                            }
                                            while (NativeWin32.FindNextFileW(handle, out fd));
                                        }
                                        finally
                                        {
                                            NativeWin32.FindClose(handle);
                                        }

                                        if (subNodes != null)
                                        {
                                            node.Children = subNodes;
                                            if (node.Depth < MaxQueueDepth)
                                            {
                                                Interlocked.Add(ref pendingItems, subNodes.Count);
                                                for (int i = 0; i < subNodes.Count; i++)
                                                {
                                                    queue.Enqueue(subNodes[i]);
                                                }
                                            }
                                            else
                                            {
                                                // Depth == MaxQueueDepth: scan children directly to cut queue overhead
                                                for (int i = 0; i < subNodes.Count; i++)
                                                {
                                                    ScanDeepSubtreeIterative(subNodes[i], nowUnix, sw, ws, ref localFiles, ref localFolders, ref localBytes);
                                                }
                                            }
                                        }
                                    }
                                }

                                if (localFiles + localFolders >= 6000)
                                {
                                    Interlocked.Add(ref _scannedFiles, localFiles);
                                    Interlocked.Add(ref _scannedFolders, localFolders);
                                    Interlocked.Add(ref _scannedBytes, localBytes);
                                    _elapsedMs = sw.ElapsedMilliseconds;
                                    _currentPath = node.Path;
                                    localFiles = 0; localFolders = 0; localBytes = 0;
                                }
                            }
                            finally
                            {
                                Interlocked.Decrement(ref activeWorkers);
                                if (Interlocked.Decrement(ref pendingItems) == 0)
                                {
                                    doneEvent.Set();
                                }
                            }
                        }
                        else
                        {
                            if (Volatile.Read(ref pendingItems) == 0 && Volatile.Read(ref activeWorkers) == 0)
                            {
                                doneEvent.Set();
                                break;
                            }
                            if (doneEvent.Wait(5)) break;
                        }
                    }

                    if (localFiles > 0 || localFolders > 0 || localBytes > 0)
                    {
                        Interlocked.Add(ref _scannedFiles, localFiles);
                        Interlocked.Add(ref _scannedFolders, localFolders);
                        Interlocked.Add(ref _scannedBytes, localBytes);
                    }
                    workerResults.Add(ws);
                });
            }

            Task.WaitAll(tasks);

            long totalSize, totalFiles, totalFolders, rootMtime;
            var rootNode = FinalizeTree(rootBuild, out totalSize, out totalFiles, out totalFolders, out rootMtime);

            var catSizes = new long[Categories.Length];
            var catCounts = new long[Categories.Length];
            var catTop = new TopTracker[Categories.Length];
            for (int i = 0; i < Categories.Length; i++) catTop[i] = new TopTracker(150);
            var forgottenTop = new TopTracker(250);

            foreach (var ws in workerResults)
            {
                for (int i = 0; i < Categories.Length; i++)
                {
                    catSizes[i] += ws.CatSizes[i];
                    catCounts[i] += ws.CatCounts[i];
                    foreach (var f in ws.CatTop[i].Items) catTop[i].Add(f);
                }
                foreach (var f in ws.Forgotten.Items) forgottenTop.Add(f);
            }

            var catsOut = new List<CategoryResult>();
            for (int i = 0; i < Categories.Length; i++)
            {
                var files = catTop[i].Items.OrderByDescending(x => x.size).ToList();
                catsOut.Add(new CategoryResult { Name = Categories[i], Size = catSizes[i], Count = catCounts[i], Files = files });
            }
            catsOut = catsOut.OrderByDescending(c => c.Size).ToList();

            var forgOut = forgottenTop.Items.OrderByDescending(x => x.size).ToList();
            sw.Stop();

            var scanRes = new DriveScanResult
            {
                Drive = driveKey,
                Root = rootNode,
                Categories = catsOut,
                Forgotten = forgOut,
                ScannedAt = NowUnixSeconds(),
                ElapsedMs = sw.ElapsedMilliseconds,
                TotalFiles = rootNode.Files,
                TotalFolders = rootNode.Folders,
                TotalBytes = rootNode.Size
            };

            lock (StateLock)
            {
                Results[driveKey] = scanRes;
                _scanning = false;
                _scannedFiles = rootNode.Files;
                _scannedFolders = rootNode.Folders;
                _scannedBytes = rootNode.Size;
                _elapsedMs = sw.ElapsedMilliseconds;
                _currentPath = rootPath;
                _scanError = null;
            }

            GC.Collect(2, GCCollectionMode.Optimized);
        }

        private static FolderNode FindFolderNode(FolderNode root, string targetPath)
        {
            string nr = Path.GetFullPath(root.Path).TrimEnd('\\');
            string nt = Path.GetFullPath(targetPath).TrimEnd('\\');
            if (nr.Equals(nt, StringComparison.OrdinalIgnoreCase)) return root;
            if (!nt.StartsWith(nr + "\\", StringComparison.OrdinalIgnoreCase)) return null;

            string rel = nt.Substring(nr.Length + 1);
            var curr = root;
            foreach (var part in rel.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
            {
                FolderNode next;
                if (!curr.Children.TryGetValue(part, out next)) return null;
                curr = next;
            }
            return curr;
        }

        private static bool IsSameOrChildPath(string candidate, string targetNorm)
        {
            return candidate.Equals(targetNorm, StringComparison.OrdinalIgnoreCase) ||
                   candidate.StartsWith(targetNorm + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static void RemovePathFromCache(
            string targetPath,
            bool isDir,
            long knownSize,
            long knownFiles,
            long knownFolders,
            int fileCatIdx,
            long[] folderCatSizes,
            long[] folderCatCounts)
        {
            string norm = Path.GetFullPath(targetPath).TrimEnd('\\');
            string drive = NormalizeDriveKey(Path.GetPathRoot(norm));
            lock (StateLock)
            {
                DriveScanResult res;
                if (!Results.TryGetValue(drive, out res)) return;

                string parentDir = Path.GetDirectoryName(norm);
                string name = Path.GetFileName(norm);

                long removedSize = knownSize;
                long removedFiles = knownFiles;
                long removedFolders = isDir ? (1 + knownFolders) : 0;

                if (isDir && !string.IsNullOrEmpty(parentDir))
                {
                    var pNode = FindFolderNode(res.Root, parentDir);
                    FolderNode removedChild;
                    if (pNode != null && pNode.Children.TryGetValue(name, out removedChild))
                    {
                        if (removedSize == 0) removedSize = removedChild.Size;
                        if (removedFiles == 0) removedFiles = removedChild.Files;
                        if (removedFolders <= 1) removedFolders = 1 + removedChild.Folders;
                        pNode.Children.Remove(name);
                    }
                }

                // Subtract from root + every cached ancestor along parentDir
                res.TotalBytes = Math.Max(0L, res.TotalBytes - removedSize);
                res.TotalFiles = Math.Max(0L, res.TotalFiles - removedFiles);
                res.TotalFolders = Math.Max(0L, res.TotalFolders - removedFolders);

                res.Root.Size = Math.Max(0L, res.Root.Size - removedSize);
                res.Root.Files = Math.Max(0L, res.Root.Files - removedFiles);
                res.Root.Folders = Math.Max(0L, res.Root.Folders - removedFolders);

                if (!string.IsNullOrEmpty(parentDir))
                {
                    string nr = Path.GetFullPath(res.Root.Path).TrimEnd('\\');
                    string np = Path.GetFullPath(parentDir).TrimEnd('\\');
                    if (np.StartsWith(nr + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        var curr = res.Root;
                        foreach (var part in np.Substring(nr.Length + 1).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            if (!curr.Children.TryGetValue(part, out curr)) break;
                            curr.Size = Math.Max(0L, curr.Size - removedSize);
                            curr.Files = Math.Max(0L, curr.Files - removedFiles);
                            curr.Folders = Math.Max(0L, curr.Folders - removedFolders);
                        }
                    }
                }

                // Update category sizes, counts, and top file lists
                if (!isDir && fileCatIdx >= 0)
                {
                    string catName = Categories[fileCatIdx];
                    var cat = res.Categories.FirstOrDefault(c => c.Name.Equals(catName, StringComparison.OrdinalIgnoreCase));
                    if (cat != null)
                    {
                        cat.Size = Math.Max(0L, cat.Size - removedSize);
                        cat.Count = Math.Max(0L, cat.Count - 1);
                    }
                }
                else if (isDir && folderCatSizes != null && folderCatCounts != null)
                {
                    for (int i = 0; i < Categories.Length; i++)
                    {
                        if (folderCatSizes[i] == 0 && folderCatCounts[i] == 0) continue;
                        string catName = Categories[i];
                        var cat = res.Categories.FirstOrDefault(c => c.Name.Equals(catName, StringComparison.OrdinalIgnoreCase));
                        if (cat != null)
                        {
                            cat.Size = Math.Max(0L, cat.Size - folderCatSizes[i]);
                            cat.Count = Math.Max(0L, cat.Count - folderCatCounts[i]);
                        }
                    }
                }

                foreach (var c in res.Categories)
                {
                    c.Files.RemoveAll(x => IsSameOrChildPath(x.path, norm));
                }
                res.Categories = res.Categories.OrderByDescending(c => c.Size).ToList();
                res.Forgotten.RemoveAll(x => IsSameOrChildPath(x.path, norm));
            }
        }

        private static void QuickFolderStatsWin32(string dirPath, out long size, out long files, out long folders, out long maxMtime)
        {
            QuickFolderBreakdownWin32(dirPath, out size, out files, out folders, out maxMtime, null, null);
        }

        private static void QuickFolderBreakdownWin32(
            string dirPath, out long size, out long files, out long folders, out long maxMtime,
            long[] catSizes, long[] catCounts)
        {
            size = 0; files = 0; folders = 0; maxMtime = 0;
            var stack = new Stack<string>();
            stack.Push(dirPath);

            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                NativeWin32.WIN32_FIND_DATAW fd;
                IntPtr handle = NativeWin32.FindFirstFileExW(
                    ToWin32SearchPattern(cur),
                    NativeWin32.FindExInfoBasic,
                    out fd,
                    NativeWin32.FindExSearchNameMatch,
                    IntPtr.Zero,
                    NativeWin32.FIND_FIRST_EX_LARGE_FETCH);

                if (handle == NativeWin32.INVALID_HANDLE_VALUE) continue;

                try
                {
                    do
                    {
                        string name = fd.cFileName;
                        if (name == "." || name == "..") continue;

                        uint attrs = fd.dwFileAttributes;
                        if ((attrs & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            if ((attrs & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;
                            if (SkipDirs.Contains(name)) continue;
                            folders++;
                            long mt = FileTimeToUnixSeconds(fd.ftLastWriteTime);
                            if (mt > maxMtime) maxMtime = mt;
                            stack.Push(JoinPath(cur, name));
                        }
                        else
                        {
                            long fsize = ((long)fd.nFileSizeHigh << 32) | (uint)fd.nFileSizeLow;
                            size += fsize;
                            files++;
                            long mt = FileTimeToUnixSeconds(fd.ftLastWriteTime);
                            if (mt > maxMtime) maxMtime = mt;

                            if (catSizes != null && catCounts != null)
                            {
                                int ci = ClassifyFileIndex(JoinPath(cur, name), name);
                                catSizes[ci] += fsize;
                                catCounts[ci] += 1;
                            }
                        }
                    }
                    while (NativeWin32.FindNextFileW(handle, out fd));
                }
                finally
                {
                    NativeWin32.FindClose(handle);
                }
            }
        }

        private static Dictionary<string, object> BuildSummary(DriveScanResult res)
        {
            var cats = res.Categories.Select(c => new Dictionary<string, object>
            {
                { "name", c.Name }, { "size", c.Size }, { "count", c.Count }
            }).ToList();

            return new Dictionary<string, object>
            {
                { "scanned", true },
                { "drive", res.Drive },
                { "scannedAt", res.ScannedAt },
                { "elapsedMs", res.ElapsedMs },
                { "totalFiles", res.TotalFiles },
                { "totalFolders", res.TotalFolders },
                { "totalBytes", res.TotalBytes },
                { "categories", cats },
                { "forgottenCount", res.Forgotten.Count }
            };
        }

        public static Dictionary<string, object> GetSummary(string drive)
        {
            string dk = NormalizeDriveKey(drive);
            lock (StateLock)
            {
                DriveScanResult res;
                if (!Results.TryGetValue(dk, out res))
                    return new Dictionary<string, object> { { "scanned", false }, { "drive", dk } };
                return BuildSummary(res);
            }
        }

        public static Dictionary<string, object> GetFolder(string drive, string folderPath)
        {
            string dk = NormalizeDriveKey(drive);
            string target = string.IsNullOrWhiteSpace(folderPath) ? dk + "\\" : Path.GetFullPath(folderPath);
            if (!Directory.Exists(target)) throw new Exception("Folder not found.");

            FolderNode cachedNode = null;
            Dictionary<string, FolderNode> cachedChildren = null;
            lock (StateLock)
            {
                DriveScanResult res;
                if (Results.TryGetValue(dk, out res))
                {
                    cachedNode = FindFolderNode(res.Root, target);
                    if (cachedNode != null)
                        cachedChildren = new Dictionary<string, FolderNode>(cachedNode.Children, StringComparer.OrdinalIgnoreCase);
                }
            }

            string rootFull = dk + "\\";
            var breadcrumbs = new List<Dictionary<string, string>>
            {
                new Dictionary<string, string> { { "name", rootFull }, { "path", rootFull } }
            };
            string trimTarget = target.TrimEnd('\\');
            string trimRoot = rootFull.TrimEnd('\\');
            if (!trimTarget.Equals(trimRoot, StringComparison.OrdinalIgnoreCase) &&
                trimTarget.StartsWith(trimRoot + "\\", StringComparison.OrdinalIgnoreCase))
            {
                string accum = trimRoot;
                foreach (var part in trimTarget.Substring(trimRoot.Length + 1).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    accum = accum + "\\" + part;
                    breadcrumbs.Add(new Dictionary<string, string> { { "name", part }, { "path", accum } });
                }
            }

            long nowUnix = NowUnixSeconds();
            var items = new List<Dictionary<string, object>>();
            long directFiles = 0, directFolders = 0;

            NativeWin32.WIN32_FIND_DATAW fd;
            IntPtr handle = NativeWin32.FindFirstFileExW(
                ToWin32SearchPattern(target),
                NativeWin32.FindExInfoBasic,
                out fd,
                NativeWin32.FindExSearchNameMatch,
                IntPtr.Zero,
                NativeWin32.FIND_FIRST_EX_LARGE_FETCH);

            if (handle != NativeWin32.INVALID_HANDLE_VALUE)
            {
                try
                {
                    do
                    {
                        string name = fd.cFileName;
                        if (name == "." || name == "..") continue;
                        uint attrs = fd.dwFileAttributes;
                        string full = JoinPath(target, name);

                        if ((attrs & NativeWin32.FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            if (SkipDirs.Contains(name)) continue;
                            if ((attrs & NativeWin32.FILE_ATTRIBUTE_REPARSE_POINT) != 0) continue;
                            directFolders++;

                            long fsize, ffiles, ffolders, fmtime;
                            FolderNode cnode = null;
                            if (cachedChildren != null && cachedChildren.TryGetValue(name, out cnode))
                            {
                                fsize = cnode.Size; ffiles = cnode.Files; ffolders = cnode.Folders;
                                fmtime = cnode.Mtime > 0 ? cnode.Mtime : FileTimeToUnixSeconds(fd.ftLastWriteTime);
                            }
                            else
                            {
                                QuickFolderStatsWin32(full, out fsize, out ffiles, out ffolders, out fmtime);
                                if (fmtime == 0) fmtime = FileTimeToUnixSeconds(fd.ftLastWriteTime);
                            }

                            items.Add(new Dictionary<string, object>
                            {
                                { "type", "folder" },
                                { "name", name },
                                { "path", full },
                                { "size", fsize },
                                { "pct", 0.0 },
                                { "files", ffiles },
                                { "folders", ffolders },
                                { "mtime", fmtime }
                            });
                        }
                        else
                        {
                            directFiles++;
                            long fsize = ((long)fd.nFileSizeHigh << 32) | (uint)fd.nFileSizeLow;
                            long fmtime = FileTimeToUnixSeconds(fd.ftLastWriteTime);
                            int ci = ClassifyFileIndex(full, name);
                            items.Add(new Dictionary<string, object>
                            {
                                { "type", "file" },
                                { "name", name },
                                { "path", full },
                                { "size", fsize },
                                { "pct", 0.0 },
                                { "category", Categories[ci] },
                                { "mtime", fmtime },
                                { "ageDays", (int)Math.Max(0L, (nowUnix - fmtime) / 86400L) }
                            });
                        }
                    }
                    while (NativeWin32.FindNextFileW(handle, out fd));
                }
                finally
                {
                    NativeWin32.FindClose(handle);
                }
            }

            long itemsSum = items.Sum(i => Convert.ToInt64(i["size"]));
            long totalSize = (cachedNode != null && cachedNode.Size > 0) ? Math.Max(cachedNode.Size, itemsSum) : itemsSum;
            double denom = totalSize > 0 ? totalSize : 1.0;
            foreach (var it in items)
            {
                long sz = Convert.ToInt64(it["size"]);
                it["pct"] = totalSize > 0 ? Math.Round((sz * 100.0) / denom, 1) : 0.0;
            }

            items = items.OrderByDescending(i => Convert.ToInt64(i["size"])).Take(300).ToList();

            return new Dictionary<string, object>
            {
                { "drive", dk },
                { "path", target },
                { "size", totalSize },
                { "files", cachedNode != null ? cachedNode.Files : directFiles },
                { "folders", cachedNode != null ? cachedNode.Folders : directFolders },
                { "breadcrumbs", breadcrumbs },
                { "items", items }
            };
        }

        public static Dictionary<string, object> GetCategory(string drive, string name)
        {
            string dk = NormalizeDriveKey(drive);
            lock (StateLock)
            {
                DriveScanResult res;
                if (!Results.TryGetValue(dk, out res)) throw new Exception("Drive not scanned yet.");
                var cat = res.Categories.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (cat == null) throw new Exception("Category not found.");
                return new Dictionary<string, object>
                {
                    { "drive", dk },
                    { "name", cat.Name },
                    { "size", cat.Size },
                    { "count", cat.Count },
                    { "files", cat.Files }
                };
            }
        }

        public static Dictionary<string, object> GetForgotten(string drive, string mode)
        {
            string dk = NormalizeDriveKey(drive);
            long minBytes = 500L * 1024 * 1024;
            int minDays = 180;
            lock (StateLock)
            {
                DriveScanResult res;
                if (!Results.TryGetValue(dk, out res)) throw new Exception("Drive not scanned yet.");
                IEnumerable<FileRecord> q = res.Forgotten;
                if (mode == "huge") q = q.Where(f => f.size >= minBytes);
                else if (mode == "old") q = q.Where(f => f.ageDays >= minDays);
                else if (mode == "both") q = q.Where(f => f.size >= minBytes && f.ageDays >= minDays);
                return new Dictionary<string, object> { { "drive", dk }, { "files", q.ToList() } };
            }
        }

        public static Dictionary<string, object> RevealPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new Exception("Missing path.");
            string norm = Path.GetFullPath(path).TrimEnd('\\');
            if (norm.Length == 2 && norm[1] == ':') norm += "\\";
            if (!File.Exists(norm) && !Directory.Exists(norm)) throw new Exception("Path does not exist.");

            return RunOnSta(() =>
            {
                try { NativeWin32.AllowSetForegroundWindow(NativeWin32.ASFW_ANY); } catch { }

                IntPtr pidl = NativeWin32.ILCreateFromPathW(norm);
                if (pidl != IntPtr.Zero)
                {
                    try
                    {
                        int hr = NativeWin32.SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0);
                        if (hr == 0)
                        {
                            return new Dictionary<string, object> { { "ok", true }, { "method", "shell" } };
                        }
                    }
                    finally
                    {
                        NativeWin32.ILFree(pidl);
                    }
                }

                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + norm + "\"") { UseShellExecute = true });
                return new Dictionary<string, object> { { "ok", true }, { "method", "explorer" } };
            });
        }
    }

    internal sealed class SplashForm : Form
    {
        public SplashForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }
    }

    internal sealed class MainForm : Form
    {
        private readonly WebView2 _webView;
        private readonly Assembly _asm = Assembly.GetExecutingAssembly();
        private SplashForm _splashForm;
        private System.Windows.Forms.Timer _splashTimer;
        private System.Windows.Forms.Timer _splashFallbackTimer;
        private Image _splashIcon;
        private float _splashPhase;
        private bool _splashIsDark;
        private bool _splashDismissing;
        private bool _splashDismissed;

        public MainForm()
        {
            Text = "Slate";
            Width = 1180;
            Height = 780;
            MinimumSize = new Size(760, 540);
            StartPosition = FormStartPosition.CenterScreen;
            WindowState = FormWindowState.Maximized;
            _splashIsDark = string.Equals(LoadSavedTheme(), "dark", StringComparison.OrdinalIgnoreCase);
            Color bg = _splashIsDark ? Color.Black : Color.FromArgb(245, 245, 247);
            BackColor = bg;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            DiskEngine.AttachUiForm(this);

            _webView = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = bg };
            Controls.Add(_webView);

            Shown += (s, e) => InitSplashOverlay(bg);
            LocationChanged += (s, e) => SyncSplashBounds();
            SizeChanged += (s, e) => SyncSplashBounds();
            Load += async (s, e) => await InitWebViewAsync();
        }

        private static string GetThemePrefPath()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Slate",
                "theme.txt"
            );
        }

        private static string LoadSavedTheme()
        {
            try
            {
                string p = GetThemePrefPath();
                if (File.Exists(p)) return File.ReadAllText(p).Trim();
            }
            catch { }
            return "dark";
        }

        private static void SaveThemePref(string theme)
        {
            try
            {
                string p = GetThemePrefPath();
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                File.WriteAllText(p, string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase) ? "dark" : "light");
            }
            catch { }
        }

        private void SyncSplashBounds()
        {
            if (_splashForm == null || _splashForm.IsDisposed) return;
            try
            {
                Rectangle clientRect = RectangleToScreen(ClientRectangle);
                _splashForm.Bounds = clientRect;
            }
            catch { }
        }

        private void InitSplashOverlay(Color bg)
        {
            if (_splashDismissed || _splashForm != null) return;
            try
            {
                using (var s = _asm.GetManifestResourceStream("dist/icon.png"))
                {
                    if (s != null) _splashIcon = Image.FromStream(s);
                }
            }
            catch { }

            _splashForm = new SplashForm
            {
                BackColor = bg,
                Opacity = 1.0
            };
            _splashForm.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    NativeWin32.ReleaseCapture();
                    NativeWin32.SendMessage(Handle, 0x00A1, new IntPtr(2), IntPtr.Zero);
                }
            };
            _splashForm.Paint += PaintSplash;
            SyncSplashBounds();
            _splashForm.Show(this);

            _splashTimer = new System.Windows.Forms.Timer { Interval = 16 };
            _splashTimer.Tick += (s, e) =>
            {
                if (_splashDismissing)
                {
                    if (_splashForm != null && !_splashForm.IsDisposed)
                    {
                        double next = _splashForm.Opacity - 0.14;
                        if (next <= 0.02)
                        {
                            FinishDismissSplash();
                            return;
                        }
                        _splashForm.Opacity = next;
                    }
                    else
                    {
                        FinishDismissSplash();
                    }
                    return;
                }
                _splashPhase = (_splashPhase + 0.032f) % 2f;
                if (_splashForm != null && !_splashForm.IsDisposed) _splashForm.Invalidate();
            };
            _splashTimer.Start();

            _splashFallbackTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _splashFallbackTimer.Tick += (s, e) => DismissSplash();
            _splashFallbackTimer.Start();
        }

        private void PaintSplash(object sender, PaintEventArgs e)
        {
            if (_splashForm == null || _splashForm.IsDisposed) return;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            float scale = g.DpiX / 96f;
            int w = _splashForm.ClientSize.Width;
            int h = _splashForm.ClientSize.Height;
            int cx = w / 2;
            int cy = h / 2 - (int)(12 * scale);

            int iconSize = (int)(64 * scale);
            int gap1 = (int)(16 * scale);
            int gap2 = (int)(6 * scale);
            int gap3 = (int)(22 * scale);
            int trackW = (int)(132 * scale);
            int trackH = Math.Max(3, (int)(3 * scale));

            Color titleColor = _splashIsDark ? Color.FromArgb(245, 245, 247) : Color.FromArgb(29, 29, 31);
            Color subColor = _splashIsDark ? Color.FromArgb(142, 142, 147) : Color.FromArgb(110, 110, 115);
            Color trackColor = _splashIsDark ? Color.FromArgb(38, 38, 42) : Color.FromArgb(220, 220, 224);
            Color barColor = _splashIsDark ? Color.FromArgb(245, 245, 247) : Color.FromArgb(29, 29, 31);

            using (var titleFont = new Font("Segoe UI", 18f, FontStyle.Bold))
            using (var subFont = new Font("Segoe UI", 9.5f, FontStyle.Regular))
            {
                SizeF titleSz = g.MeasureString("Slate", titleFont);
                SizeF subSz = g.MeasureString("Disk Space Analyzer", subFont);
                float totalH = (_splashIcon != null ? iconSize + gap1 : 0) + titleSz.Height + gap2 + subSz.Height + gap3 + trackH;
                float y = cy - totalH / 2f;

                if (_splashIcon != null)
                {
                    g.DrawImage(_splashIcon, new RectangleF(cx - iconSize / 2f, y, iconSize, iconSize));
                    y += iconSize + gap1;
                }

                using (var tb = new SolidBrush(titleColor))
                    g.DrawString("Slate", titleFont, tb, cx - titleSz.Width / 2f, y);
                y += titleSz.Height + gap2;

                using (var sb = new SolidBrush(subColor))
                    g.DrawString("Disk Space Analyzer", subFont, sb, cx - subSz.Width / 2f, y);
                y += subSz.Height + gap3;

                float trackX = cx - trackW / 2f;
                using (var trkBrush = new SolidBrush(trackColor))
                using (var trkPath = CreateRoundRect(trackX, y, trackW, trackH, trackH / 2f))
                {
                    g.FillPath(trkBrush, trkPath);
                }

                float t = _splashPhase <= 1f ? _splashPhase : 2f - _splashPhase;
                float eased = t * t * (3f - 2f * t);
                float pillW = trackW * 0.34f;
                float pillX = trackX + (trackW - pillW) * eased;
                using (var barBrush = new SolidBrush(barColor))
                using (var barPath = CreateRoundRect(pillX, y, pillW, trackH, trackH / 2f))
                {
                    g.FillPath(barBrush, barPath);
                }
            }
        }

        private static System.Drawing.Drawing2D.GraphicsPath CreateRoundRect(float x, float y, float w, float h, float r)
        {
            var path = new System.Drawing.Drawing2D.GraphicsPath();
            float d = Math.Min(r * 2f, Math.Min(w, h));
            if (d <= 0f)
            {
                path.AddRectangle(new RectangleF(x, y, w, h));
                return path;
            }
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private void DismissSplash()
        {
            if (_splashDismissed || _splashDismissing) return;
            _splashDismissing = true;
            if (_splashFallbackTimer != null) { _splashFallbackTimer.Stop(); _splashFallbackTimer.Dispose(); _splashFallbackTimer = null; }
            if (_splashForm == null || _splashForm.IsDisposed || _splashTimer == null)
            {
                FinishDismissSplash();
            }
        }

        private void FinishDismissSplash()
        {
            if (_splashDismissed) return;
            _splashDismissed = true;
            _splashDismissing = false;
            try
            {
                if (_splashTimer != null) { _splashTimer.Stop(); _splashTimer.Dispose(); _splashTimer = null; }
                if (_splashFallbackTimer != null) { _splashFallbackTimer.Stop(); _splashFallbackTimer.Dispose(); _splashFallbackTimer = null; }
                if (_splashForm != null)
                {
                    _splashForm.Close();
                    _splashForm.Dispose();
                    _splashForm = null;
                }
                if (_splashIcon != null) { _splashIcon.Dispose(); _splashIcon = null; }
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            // Remove standard OS title bar while keeping native snap, shadow, and resize borders
            if (m.Msg == 0x0083 && m.WParam != IntPtr.Zero)
            {
                if (NativeWin32.IsZoomed(Handle) || WindowState == FormWindowState.Maximized)
                {
                    var rc = (NativeWin32.NCCALCSIZE_PARAMS)Marshal.PtrToStructure(m.LParam, typeof(NativeWin32.NCCALCSIZE_PARAMS));
                    var wa = Screen.FromHandle(Handle).WorkingArea;
                    rc.rgrc0.Left = wa.Left;
                    rc.rgrc0.Top = wa.Top;
                    rc.rgrc0.Right = wa.Right;
                    rc.rgrc0.Bottom = wa.Bottom;
                    Marshal.StructureToPtr(rc, m.LParam, false);
                }
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        private void ApplyTitlebarTheme(string theme)
        {
            try
            {
                SaveThemePref(theme);
                int dark = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                NativeWin32.DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
                Color bg = dark == 1 ? Color.Black : Color.FromArgb(245, 245, 247);
                BackColor = bg;
                if (_webView != null) _webView.DefaultBackgroundColor = bg;
            }
            catch { }
        }

        private async Task InitWebViewAsync()
        {
            try
            {
                string userData = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Slate",
                    "WebView2"
                );
                Directory.CreateDirectory(userData);
                var env = await CoreWebView2Environment.CreateAsync(null, userData);
                await _webView.EnsureCoreWebView2Async(env);

                var core = _webView.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsStatusBarEnabled = false;

                core.AddWebResourceRequestedFilter("https://slate.local/*", CoreWebView2WebResourceContext.All);
                core.WebResourceRequested += (s, args) =>
                {
                    var uri = new Uri(args.Request.Uri);
                    string rel = uri.AbsolutePath.TrimStart('/');
                    if (string.IsNullOrEmpty(rel)) rel = "index.html";
                    string resName = "dist/" + rel;
                    Stream stream = _asm.GetManifestResourceStream(resName);
                    if (stream == null)
                    {
                        stream = _asm.GetManifestResourceStream("dist/index.html");
                        rel = "index.html";
                    }
                    if (stream != null)
                    {
                        string mime = GetMime(rel);
                        args.Response = env.CreateWebResourceResponse(
                            stream, 200, "OK",
                            "Content-Type: " + mime + "\r\nAccess-Control-Allow-Origin: *"
                        );
                    }
                };

                core.WebMessageReceived += (s, args) =>
                {
                    string raw = args.TryGetWebMessageAsString();
                    Task.Run(() => HandleMessage(core, raw));
                };

                core.Navigate("https://slate.local/index.html");
            }
            catch (Exception ex)
            {
                DismissSplash();
                MessageBox.Show("WebView2 failed to initialize:\n\n" + ex.Message, "Slate", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void HandleMessage(CoreWebView2 core, string raw)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            int id = 0;
            try
            {
                var req = json.Deserialize<Dictionary<string, object>>(raw);
                id = Convert.ToInt32(req["id"]);
                string cmd = Convert.ToString(req["cmd"]);
                var args = req.ContainsKey("args") && req["args"] is Dictionary<string, object>
                    ? (Dictionary<string, object>)req["args"]
                    : new Dictionary<string, object>();

                object result;
                switch (cmd)
                {
                    case "winMinimize":
                        BeginInvoke((Action)(() => WindowState = FormWindowState.Minimized));
                        result = new Dictionary<string, object> { { "ok", true } };
                        break;
                    case "winToggleMaximize":
                        bool isMaxAfter = false;
                        Invoke((Action)(() =>
                        {
                            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                            isMaxAfter = WindowState == FormWindowState.Maximized;
                        }));
                        result = new Dictionary<string, object> { { "maximized", isMaxAfter } };
                        break;
                    case "winClose":
                        BeginInvoke((Action)(() => Close()));
                        result = new Dictionary<string, object> { { "ok", true } };
                        break;
                    case "winDrag":
                        BeginInvoke((Action)(() =>
                        {
                            NativeWin32.ReleaseCapture();
                            NativeWin32.SendMessage(Handle, 0x00A1, new IntPtr(2), IntPtr.Zero);
                        }));
                        result = new Dictionary<string, object> { { "ok", true } };
                        break;
                    case "winGetState":
                        bool curMax = false;
                        Invoke((Action)(() => curMax = WindowState == FormWindowState.Maximized));
                        result = new Dictionary<string, object> { { "maximized", curMax } };
                        break;
                    case "openUrl":
                        string targetUrl = args.ContainsKey("url") ? Convert.ToString(args["url"]) : "";
                        if (!string.IsNullOrEmpty(targetUrl) && (targetUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || targetUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
                        {
                            Process.Start(new ProcessStartInfo(targetUrl) { UseShellExecute = true });
                        }
                        result = new Dictionary<string, object> { { "ok", true } };
                        break;
                    case "appReady":
                        BeginInvoke((Action)DismissSplash);
                        result = new Dictionary<string, object> { { "ok", true } };
                        break;
                    case "setTheme":
                        string theme = args.ContainsKey("theme") ? Convert.ToString(args["theme"]) : "light";
                        BeginInvoke((Action)(() => ApplyTitlebarTheme(theme)));
                        result = new Dictionary<string, object> { { "ok", true } };
                        break;
                    case "getDrives":
                        result = DiskEngine.GetDrives();
                        break;
                    case "startScan":
                        result = DiskEngine.StartScan(args.ContainsKey("drive") ? Convert.ToString(args["drive"]) : "C:");
                        break;
                    case "getScanStatus":
                        result = DiskEngine.GetScanStatus();
                        break;
                    case "getSummary":
                        result = DiskEngine.GetSummary(args.ContainsKey("drive") ? Convert.ToString(args["drive"]) : "C:");
                        break;
                    case "getFolder":
                        result = DiskEngine.GetFolder(
                            args.ContainsKey("drive") ? Convert.ToString(args["drive"]) : "C:",
                            args.ContainsKey("path") ? Convert.ToString(args["path"]) : null
                        );
                        break;
                    case "getCategory":
                        result = DiskEngine.GetCategory(
                            args.ContainsKey("drive") ? Convert.ToString(args["drive"]) : "C:",
                            args.ContainsKey("name") ? Convert.ToString(args["name"]) : "Videos"
                        );
                        break;
                    case "getForgotten":
                        result = DiskEngine.GetForgotten(
                            args.ContainsKey("drive") ? Convert.ToString(args["drive"]) : "C:",
                            args.ContainsKey("mode") ? Convert.ToString(args["mode"]) : "all"
                        );
                        break;
                    case "revealPath":
                        result = DiskEngine.RevealPath(args.ContainsKey("path") ? Convert.ToString(args["path"]) : "");
                        break;
                    case "moveToTrash":
                        result = DiskEngine.MoveToTrash(args.ContainsKey("path") ? Convert.ToString(args["path"]) : "");
                        break;
                    case "emptyTrash":
                        result = DiskEngine.EmptyTrash();
                        break;
                    case "checkForUpdates":
                        result = UpdateManager.CheckForUpdates();
                        break;
                    case "installUpdate":
                        result = UpdateManager.InstallUpdate(
                            args.ContainsKey("url") ? Convert.ToString(args["url"]) : "",
                            args.ContainsKey("version") ? Convert.ToString(args["version"]) : ""
                        );
                        BeginInvoke((Action)(() => Application.Exit()));
                        break;
                    default:
                        throw new Exception("Unknown command: " + cmd);
                }

                string payload = json.Serialize(new Dictionary<string, object> { { "id", id }, { "result", result } });
                BeginInvoke((Action)(() => { try { core.PostWebMessageAsString(payload); } catch { } }));
            }
            catch (Exception ex)
            {
                string payload = json.Serialize(new Dictionary<string, object> { { "id", id }, { "error", ex.Message } });
                try { BeginInvoke((Action)(() => { try { core.PostWebMessageAsString(payload); } catch { } })); } catch { }
            }
        }

        private static string GetMime(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            switch (ext)
            {
                case ".html": return "text/html; charset=utf-8";
                case ".js": return "application/javascript; charset=utf-8";
                case ".css": return "text/css; charset=utf-8";
                case ".png": return "image/png";
                case ".ico": return "image/x-icon";
                case ".svg": return "image/svg+xml";
                case ".woff2": return "font/woff2";
                case ".woff": return "font/woff";
                case ".json": return "application/json; charset=utf-8";
                default: return "application/octet-stream";
            }
        }
    }

    internal static class UpdateManager
    {
        public const string AppVersion = "1.0.0";
        public const string GitHubRepo = "whsiamhasan/Slate";

        static UpdateManager()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }
        }

        private static Version ParseSemVer(string tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return new Version(0, 0, 0);
            string clean = tag.Trim().TrimStart('v', 'V');
            int dash = clean.IndexOf('-');
            if (dash > 0) clean = clean.Substring(0, dash);
            Version v;
            return Version.TryParse(clean, out v) ? v : new Version(0, 0, 0);
        }

        public static Dictionary<string, object> CheckForUpdates()
        {
            var res = new Dictionary<string, object>
            {
                { "currentVersion", AppVersion },
                { "updateAvailable", false },
                { "repo", GitHubRepo }
            };

            try
            {
                string apiUrl = "https://api.github.com/repos/" + GitHubRepo + "/releases/latest";
                var req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.Method = "GET";
                req.UserAgent = "Slate/" + AppVersion;
                req.Accept = "application/vnd.github+json";
                req.Timeout = 8000;
                req.ReadWriteTimeout = 8000;

                string body;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var stream = resp.GetResponseStream())
                using (var reader = new StreamReader(stream))
                {
                    body = reader.ReadToEnd();
                }

                var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var data = json.Deserialize<Dictionary<string, object>>(body);
                string tagName = data.ContainsKey("tag_name") ? Convert.ToString(data["tag_name"]) : "";
                string htmlUrl = data.ContainsKey("html_url") ? Convert.ToString(data["html_url"]) : "";
                string notes = data.ContainsKey("body") ? Convert.ToString(data["body"]) : "";

                string downloadUrl = "";
                string assetName = "";
                long assetSize = 0;

                if (data.ContainsKey("assets") && data["assets"] is System.Collections.ArrayList)
                {
                    var assets = (System.Collections.ArrayList)data["assets"];
                    foreach (var item in assets)
                    {
                        var asset = item as Dictionary<string, object>;
                        if (asset == null) continue;
                        string name = asset.ContainsKey("name") ? Convert.ToString(asset["name"]) : "";
                        if (name.EndsWith("Setup.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            assetName = name;
                            downloadUrl = asset.ContainsKey("browser_download_url") ? Convert.ToString(asset["browser_download_url"]) : "";
                            if (asset.ContainsKey("size")) assetSize = Convert.ToInt64(asset["size"]);
                            break;
                        }
                    }
                }

                Version currentVer = ParseSemVer(AppVersion);
                Version latestVer = ParseSemVer(tagName);
                bool hasUpdate = latestVer > currentVer && !string.IsNullOrEmpty(downloadUrl);

                res["latestVersion"] = tagName.TrimStart('v', 'V');
                res["tagName"] = tagName;
                res["updateAvailable"] = hasUpdate;
                res["downloadUrl"] = downloadUrl;
                res["releaseUrl"] = htmlUrl;
                res["notes"] = notes;
                res["assetName"] = assetName;
                res["size"] = assetSize;
            }
            catch (WebException wex)
            {
                var httpResp = wex.Response as HttpWebResponse;
                if (httpResp != null && httpResp.StatusCode == HttpStatusCode.NotFound)
                {
                    res["latestVersion"] = AppVersion;
                    res["updateAvailable"] = false;
                }
                else
                {
                    res["error"] = wex.Message;
                }
            }
            catch (Exception ex)
            {
                res["error"] = ex.Message;
            }

            return res;
        }

        public static Dictionary<string, object> InstallUpdate(string url, string version)
        {
            if (string.IsNullOrWhiteSpace(url) ||
                (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) &&
                 !url.StartsWith("https://objects.githubusercontent.com/", StringComparison.OrdinalIgnoreCase)))
            {
                throw new Exception("Invalid update download URL.");
            }

            string safeVer = string.IsNullOrWhiteSpace(version) ? "latest" : new string(version.Where(c => char.IsLetterOrDigit(c) || c == '.' || c == '-').ToArray());
            string tempSetup = Path.Combine(Path.GetTempPath(), "Slate-Setup-" + safeVer + ".exe");
            string tempCmd = Path.Combine(Path.GetTempPath(), "slate-self-update.cmd");

            using (var wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "Slate/" + AppVersion);
                wc.DownloadFile(url, tempSetup);
            }

            if (!File.Exists(tempSetup) || new FileInfo(tempSetup).Length < 102400)
            {
                throw new Exception("Downloaded installer appears incomplete.");
            }

            string installDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            int pid = Process.GetCurrentProcess().Id;

            string script =
                "@echo off\r\n" +
                "setlocal\r\n" +
                "set \"PID=" + pid + "\"\r\n" +
                "set \"SETUP=" + tempSetup + "\"\r\n" +
                "set \"DIR=" + installDir + "\"\r\n" +
                "for /L %%i in (1,1,30) do (\r\n" +
                "  tasklist /FI \"PID eq %PID%\" 2>NUL | find /I \"%PID%\" >NUL\r\n" +
                "  if errorlevel 1 goto :install\r\n" +
                "  timeout /t 1 /nobreak >NUL\r\n" +
                ")\r\n" +
                ":install\r\n" +
                "\"%SETUP%\" /S \"%DIR%\"\r\n" +
                "if exist \"%DIR%\\Slate.exe\" start \"\" \"%DIR%\\Slate.exe\"\r\n" +
                "del /f /q \"%SETUP%\" >NUL 2>&1\r\n" +
                "del /f /q \"%~f0\" >NUL 2>&1\r\n";

            File.WriteAllText(tempCmd, script);

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + tempCmd + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            return new Dictionary<string, object> { { "ok", true }, { "installing", safeVer } };
        }
    }

    internal static class Program
    {
        private static string _nativeTempDir;

        private static void SetupEmbeddedNativeAndManagedDeps()
        {
            var asm = Assembly.GetExecutingAssembly();

            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string sideBySide = Path.Combine(exeDir, "WebView2Loader.dll");
            if (!File.Exists(sideBySide))
            {
                using (var s = asm.GetManifestResourceStream("native/WebView2Loader.dll"))
                {
                    if (s != null)
                    {
                        _nativeTempDir = Path.Combine(Path.GetTempPath(), "SlateNative");
                        Directory.CreateDirectory(_nativeTempDir);
                        string dst = Path.Combine(_nativeTempDir, "WebView2Loader.dll");
                        if (!File.Exists(dst))
                        {
                            using (var fs = File.Create(dst)) s.CopyTo(fs);
                        }
                        SetDllDirectory(_nativeTempDir);
                    }
                }
            }

            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                string shortName = new AssemblyName(args.Name).Name + ".dll";
                using (var s = asm.GetManifestResourceStream("managed/" + shortName))
                {
                    if (s == null) return null;
                    byte[] data = new byte[s.Length];
                    int read = 0;
                    while (read < data.Length)
                    {
                        int n = s.Read(data, read, data.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    return Assembly.Load(data);
                }
            };
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void RunGui()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }

        [STAThread]
        private static int Main(string[] cliArgs)
        {
            if (cliArgs.Length > 0 && cliArgs[0] == "--self-test")
            {
                return RunSelfTest();
            }

            SetupEmbeddedNativeAndManagedDeps();
            RunGui();
            return 0;
        }

        private static int RunSelfTest()
        {
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            Console.WriteLine("IS_ADMIN=" + DiskEngine.IsAdmin());
            var drives = DiskEngine.GetDrives();
            Console.WriteLine("DRIVES=" + json.Serialize(drives));

            DiskEngine.RunDriveScanSync("D:");
            var sumD = DiskEngine.GetSummary("D:");
            Console.WriteLine("SUMMARY_D=" + json.Serialize(sumD));

            var fol = DiskEngine.GetFolder("D:", @"D:\OpenCode Builds");
            Console.WriteLine("FOLDER_COUNT=" + ((List<Dictionary<string, object>>)fol["items"]).Count);

            var cat = DiskEngine.GetCategory("D:", "Videos");
            Console.WriteLine("VIDEOS_COUNT=" + cat["count"]);

            var forg = DiskEngine.GetForgotten("D:", "all");
            Console.WriteLine("FORGOTTEN_COUNT=" + ((List<FileRecord>)forg["files"]).Count);

            // Test deleting a file, a read-only file, and a folder with nested files via MTA Task.Run (same as WebView2 IPC!)
            string tf = @"D:\slate_native_test.tmp";
            File.WriteAllText(tf, "native delete test");
            var delFile = Task.Run(() => DiskEngine.MoveToTrash(tf)).GetAwaiter().GetResult();
            Console.WriteLine("DELETE_FILE=" + json.Serialize(delFile) + " EXISTS_AFTER=" + File.Exists(tf));

            string rof = @"D:\slate_ro_test.tmp";
            File.WriteAllText(rof, "readonly test");
            File.SetAttributes(rof, FileAttributes.ReadOnly);
            var delRo = Task.Run(() => DiskEngine.MoveToTrash(rof)).GetAwaiter().GetResult();
            Console.WriteLine("DELETE_RO=" + json.Serialize(delRo) + " EXISTS_AFTER=" + File.Exists(rof));

            string td = @"D:\slate_folder_test";
            Directory.CreateDirectory(Path.Combine(td, "sub"));
            File.WriteAllText(Path.Combine(td, "sub", "inner.txt"), "nested folder delete test");
            var delDir = Task.Run(() => DiskEngine.MoveToTrash(td)).GetAwaiter().GetResult();
            Console.WriteLine("DELETE_DIR=" + json.Serialize(delDir) + " EXISTS_AFTER=" + Directory.Exists(td));

            long ws = Process.GetCurrentProcess().WorkingSet64;
            Console.WriteLine("ENGINE_RAM_MB=" + Math.Round(ws / (1024.0 * 1024.0), 2));
            return 0;
        }
    }
}
