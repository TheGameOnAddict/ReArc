using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ReArc
{
    internal sealed class ArcInstall
    {
        public string Version;
        public string PackageDirectory;
        public string ExePath;
        public string DataDirectory;

        public bool IsSupported
        {
            get { return string.Equals(Version, ArcLocator.SupportedVersion, StringComparison.OrdinalIgnoreCase); }
        }
    }

    internal sealed class PatchOptions
    {
        public string Mode = "copy";
        public string StartUrl = "https://www.google.com/";
        public bool TakeShortcuts = true;
        public bool CreateStartMenuShortcut = true;
        public bool Backup = true;
        public bool ConfigureFlowLauncher = false;
        public string ArcExe = "";
        public string ArcVersion = "";
        public string ArcDataDirectory = "";
    }

    internal sealed class PatchResult
    {
        public string InstallDirectory = "";
        public string RuntimePath = "";
        public string ProfileDirectory = "";
        public string StatePath = "";
        public string ManifestPath = "";
        public string BackupDirectory = "";
        public int FilesCopied;
        public long BytesCopied;
        public string ShortcutSummary = "";
    }

    internal sealed class ShortcutEntry
    {
        public string Path = "";
        public string BackupPath = "";
        public bool IsNew;
    }

    internal sealed class ArcShortcutInfo
    {
        public string Path = "";
        public string TargetPath = "";
        public string Arguments = "";
    }

    internal static class Paths
    {
        public static string InstallDirectory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReArc"); }
        }

        public static string RuntimePath { get { return Path.Combine(InstallDirectory, "ReArc Runtime.exe"); } }
        public static string StatePath { get { return Path.Combine(InstallDirectory, "state.ini"); } }
        public static string SeedDirectory { get { return Path.Combine(InstallDirectory, "seeds"); } }
        public static string SeedAuthPath { get { return Path.Combine(SeedDirectory, "StorableAuthState.json"); } }
        public static string ShortcutManifestPath { get { return Path.Combine(InstallDirectory, "shortcut-changes.tsv"); } }
        public static string LogPath { get { return Path.Combine(InstallDirectory, "patcher.log"); } }
        public static string ConfigPath { get { return Path.Combine(InstallDirectory, "config.ini"); } }
    }

    internal static class ArcLocator
    {
        public const string SupportedVersion = "1.137.1.2";
        public const string VendorName = "TheBrowserCompany.Arc";

        public static ArcInstall Find()
        {
            // Directory.GetDirectories cannot enumerate C:\Program Files\WindowsApps
            // as a normal user, even though PowerShell's Appx cmdlets can. Ask
            // Windows PowerShell for the current user's registered Arc package.
            string query =
                "$ErrorActionPreference='Stop'; " +
                "$p=Get-AppxPackage -Name 'TheBrowserCompany.Arc' | Sort-Object Version -Descending | Select-Object -First 1; " +
                "if($p){ Write-Output ($p.InstallLocation + '|' + $p.Version + '|' + $p.PackageFamilyName) }";

            string stdout = "";
            string stderr = "";
            try
            {
                string powershell = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    @"WindowsPowerShell\v1.0\powershell.exe");
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(query));
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = powershell,
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (Process process = Process.Start(psi))
                {
                    stdout = process.StandardOutput.ReadToEnd();
                    stderr = process.StandardError.ReadToEnd();
                    process.WaitForExit(15000);
                }
            }
            catch
            {
                // Fall through to the fixed supported-version path below.
            }

            string[] parts = stdout.Trim().Split('|');
            if (parts.Length >= 3)
            {
                string installLocation = parts[0].Trim();
                string version = parts[1].Trim();
                string familyName = parts[2].Trim();
                string exe = Path.Combine(installLocation, "Arc.exe");
                if (File.Exists(exe))
                {
                    return new ArcInstall
                    {
                        Version = version,
                        PackageDirectory = installLocation,
                        ExePath = exe,
                        DataDirectory = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                            "Packages", familyName, "LocalCache", "Local", "Arc")
                    };
                }
            }

            // Last-resort fallback for the exact version this patcher supports.
            string fallbackDir = Path.Combine(
                Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "WindowsApps", VendorName + "_" + SupportedVersion + "_x64__ttt1ap7aakyb4");
            string fallbackExe = Path.Combine(fallbackDir, "Arc.exe");
            if (File.Exists(fallbackExe))
            {
                return new ArcInstall
                {
                    Version = SupportedVersion,
                    PackageDirectory = fallbackDir,
                    ExePath = fallbackExe,
                    DataDirectory = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Packages", VendorName + "_ttt1ap7aakyb4", "LocalCache", "Local", "Arc")
                };
            }

            return null;
        }
    }

    internal static class TextUtil
    {
        public static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        public static string Base64Encode(string text)
        {
            return Convert.ToBase64String(Utf8NoBom.GetBytes(text));
        }

        public static string Base64Decode(string text)
        {
            return Utf8NoBom.GetString(Convert.FromBase64String(text));
        }

        public static string Timestamp()
        {
            return DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        }
    }

    internal static class StateStore
    {
        public static Dictionary<string, string> Read()
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(Paths.StatePath))
            {
                return result;
            }

            foreach (string raw in File.ReadAllLines(Paths.StatePath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }
                result[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return result;
        }

        public static void Write(string profileName, string startUrl, string arcExe, string arcVersion)
        {
            Directory.CreateDirectory(Paths.InstallDirectory);
            File.WriteAllLines(Paths.StatePath, new string[]
            {
                "# ReArc runtime state. Written by ReArc Patcher.",
                "profile=" + profileName,
                "startUrl=" + startUrl,
                "arcExe=" + arcExe,
                "arcVersion=" + arcVersion
            }, TextUtil.Utf8NoBom);
        }

        public static string Get(Dictionary<string, string> state, string key, string fallback)
        {
            string value;
            return state.TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;
        }
    }

    internal static class ConfigStore
    {
        public static string Read(string key)
        {
            if (!File.Exists(Paths.ConfigPath))
            {
                return "";
            }
            foreach (string raw in File.ReadAllLines(Paths.ConfigPath))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(line.Substring(0, eq).Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    return line.Substring(eq + 1).Trim();
                }
            }
            return "";
        }

        public static void Write(string key, string value)
        {
            Dictionary<string, string> values =
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(Paths.ConfigPath))
            {
                foreach (string raw in File.ReadAllLines(Paths.ConfigPath))
                {
                    string line = raw.Trim();
                    int eq = line.IndexOf('=');
                    if (eq > 0)
                    {
                        values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                }
            }
            if (string.IsNullOrEmpty(value))
            {
                values.Remove(key);
            }
            else
            {
                values[key] = value;
            }
            Directory.CreateDirectory(Paths.InstallDirectory);
            List<string> lines = new List<string>();
            lines.Add("# ReArc Patcher configuration.");
            foreach (KeyValuePair<string, string> pair in values)
            {
                lines.Add(pair.Key + "=" + pair.Value);
            }
            File.WriteAllLines(Paths.ConfigPath, lines.ToArray(), TextUtil.Utf8NoBom);
        }
    }

    internal static class BackupStore
    {
        public static string DefaultRoot
        {
            get { return Path.Combine(Paths.InstallDirectory, "Backups"); }
        }

        public static string Root
        {
            get
            {
                string saved = ConfigStore.Read("backupRoot");
                if (!string.IsNullOrWhiteSpace(saved))
                {
                    try { return Path.GetFullPath(saved); }
                    catch { }
                }
                return DefaultRoot;
            }
        }

        public static void SetRoot(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
            {
                throw new InvalidOperationException("Choose a full folder path for backups.");
            }
            string full = Path.GetFullPath(path);
            Directory.CreateDirectory(full);
            ConfigStore.Write("backupRoot", full);
        }

        public static void ResetRoot()
        {
            ConfigStore.Write("backupRoot", "");
            Directory.CreateDirectory(DefaultRoot);
        }

        public static long DirectorySize(string directory)
        {
            long total = 0;
            try
            {
                foreach (string file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
                {
                    try { total += new FileInfo(file).Length; }
                    catch { }
                }
            }
            catch { }
            return total;
        }
    }

    internal static class PatchEngine
    {
        public const string SeedJson =
            "{\"version\":1,\"session\":{\"user\":{\"createdAt\":750000000.0,\"name\":\"Time Vault\"," +
            "\"avatarUrl\":\"https://arc.net/favicon.ico\",\"id\":\"timevault0000000000000000000\"," +
            "\"email\":\"timevault@example.invalid\"},\"wasExistingUser\":true,\"finishedOnboarding\":true}}";

        public const string Overrides =
            "arc-force-sign-out-enabled=false|arc-farewell-banner-enabled=false|arc-updates-dialog-enabled=false|auto-updates-enabled=false";

        private static readonly string[] TransientFiles = new string[]
        {
            "UncleanShutdownSentinel",
            "WaitingForADKNetworkConnectionSentinel",
            "User Data\\DevToolsActivePort",
            "User Data\\lockfile",
            "User Data\\SingletonLock",
            "User Data\\SingletonCookie",
            "User Data\\SingletonSocket"
        };

        public static PatchResult ApplyFiles(PatchOptions options, Action<int, string> report)
        {
            if (Process.GetProcessesByName("Arc").Length > 0)
            {
                throw new InvalidOperationException("Arc is running. Close every Arc window, then run ReArc Patcher again.");
            }

            ArcInstall arc = ArcLocator.Find();
            if (arc == null)
            {
                throw new InvalidOperationException("The installed Arc package was not found.");
            }
            if (!arc.IsSupported)
            {
                throw new InvalidOperationException(
                    "This ReArc Patcher build is validated only for Arc for Windows " +
                    ArcLocator.SupportedVersion + ". Detected version: " + arc.Version + ".");
            }

            string install = Paths.InstallDirectory;
            Directory.CreateDirectory(install);
            Directory.CreateDirectory(Paths.SeedDirectory);
            File.WriteAllText(Paths.SeedAuthPath, SeedJson, TextUtil.Utf8NoBom);

            report(1, "Installing the ReArc runtime...");
            string ownExe = Assembly.GetExecutingAssembly().Location;
            if (!SamePath(ownExe, Paths.RuntimePath))
            {
                File.Copy(ownExe, Paths.RuntimePath, true);
            }

            PatchResult result = new PatchResult
            {
                InstallDirectory = install,
                RuntimePath = Paths.RuntimePath,
                StatePath = Paths.StatePath,
                ManifestPath = Paths.ShortcutManifestPath
            };

            string timestamp = TextUtil.Timestamp();

            if (options.Backup)
            {
                report(2, "Backing up Arc's small settings files...");
                result.BackupDirectory = BackupSmallState(arc, timestamp);
            }

            string mode = (options.Mode ?? "copy").ToLowerInvariant();
            if (mode == "keep")
            {
                Dictionary<string, string> state = StateStore.Read();
                string existingProfile = StateStore.Get(state, "profile", "Profile");
                string existingDir = SafeProfileDirectory(existingProfile);
                if (!File.Exists(Path.Combine(existingDir, "StorableAuthState.json")))
                {
                    throw new InvalidOperationException(
                        "There is no existing ReArc profile to keep. Choose 'Copy my Arc data' or 'Start with a clean profile'.");
                }
                EnsureSeedInProfile(existingDir);
                result.ProfileDirectory = existingDir;
            }
            else if (mode == "clean")
            {
                string cleanDir = SafeProfileDirectory("Profile-Clean");
                Directory.CreateDirectory(cleanDir);
                File.WriteAllText(Path.Combine(cleanDir, "StorableAuthState.json"), SeedJson, TextUtil.Utf8NoBom);
                result.ProfileDirectory = cleanDir;
            }
            else if (mode == "copy")
            {
                if (string.IsNullOrEmpty(arc.DataDirectory) || !Directory.Exists(arc.DataDirectory))
                {
                    throw new InvalidOperationException("No old Arc data directory was found to copy.");
                }

                string target = SafeProfileDirectory("Profile");
                string staging = Path.Combine(install, "Profile.staging-" + timestamp);
                if (Directory.Exists(staging))
                {
                    Directory.Delete(staging, true);
                }

                report(3, "Copying your Arc data. This can take a minute for large profiles...");
                int files;
                long bytes;
                CopyTreeWithProgress(arc.DataDirectory, staging, report, out files, out bytes);
                result.FilesCopied = files;
                result.BytesCopied = bytes;

                RemoveTransients(staging);
                // The old profile is normally signed out by the sunset. Replace the
                // copied auth state with the local ReArc session before switching it in.
                File.WriteAllText(Path.Combine(staging, "StorableAuthState.json"), SeedJson, TextUtil.Utf8NoBom);

                string previous = null;
                if (Directory.Exists(target))
                {
                    previous = target + ".previous-" + timestamp;
                    Directory.Move(target, previous);
                }
                try
                {
                    Directory.Move(staging, target);
                }
                catch
                {
                    if (previous != null && !Directory.Exists(target) && Directory.Exists(previous))
                    {
                        Directory.Move(previous, target);
                    }
                    throw;
                }
                if (previous != null)
                {
                    try { Directory.Delete(previous, true); }
                    catch { }
                }
                result.ProfileDirectory = target;
            }
            else
            {
                throw new InvalidOperationException("Unknown profile mode: " + mode);
            }

            RemoveTransients(result.ProfileDirectory);
            EnsureSeedInProfile(result.ProfileDirectory);

            report(96, "Writing the ReArc launch settings...");
            string profileName = Path.GetFileName(result.ProfileDirectory.TrimEnd('\\', '/'));
            StateStore.Write(profileName, options.StartUrl, arc.ExePath, arc.Version);

            report(100, "Arc data is ready.");
            return result;
        }

        private static string SafeProfileDirectory(string profileName)
        {
            if (string.IsNullOrEmpty(profileName) ||
                profileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                profileName.Contains("..") ||
                Path.IsPathRooted(profileName))
            {
                throw new InvalidOperationException("The ReArc profile name is not valid.");
            }

            string install = Path.GetFullPath(Paths.InstallDirectory).TrimEnd('\\') + "\\";
            string result = Path.GetFullPath(Path.Combine(Paths.InstallDirectory, profileName));
            if (!result.StartsWith(install, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The ReArc profile is outside the ReArc install directory.");
            }
            return result;
        }

        private static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureSeedInProfile(string profileDirectory)
        {
            Directory.CreateDirectory(profileDirectory);
            string auth = Path.Combine(profileDirectory, "StorableAuthState.json");
            if (!File.Exists(auth))
            {
                File.WriteAllText(auth, SeedJson, TextUtil.Utf8NoBom);
            }
        }

        private static void RemoveTransients(string profileDirectory)
        {
            foreach (string relative in TransientFiles)
            {
                try
                {
                    string path = Path.Combine(profileDirectory, relative.Replace('\\', Path.DirectorySeparatorChar));
                    if (File.Exists(path))
                    {
                        File.SetAttributes(path, FileAttributes.Normal);
                        File.Delete(path);
                    }
                }
                catch
                {
                    // A leftover lock/sentinel is not a reason to lose an otherwise good profile.
                }
            }
        }

        private static string BackupSmallState(ArcInstall arc, string timestamp)
        {
            string backup = Path.Combine(BackupStore.Root, "Arc-settings-" + timestamp);
            Directory.CreateDirectory(backup);

            string localCacheLocal = Path.GetDirectoryName(arc.DataDirectory);
            if (!string.IsNullOrEmpty(localCacheLocal))
            {
                string plist = Path.Combine(localCacheLocal, "company.thebrowser.arc.plist");
                if (File.Exists(plist))
                {
                    File.Copy(plist, Path.Combine(backup, Path.GetFileName(plist)), true);
                }
            }

            if (Directory.Exists(arc.DataDirectory))
            {
                foreach (string file in Directory.GetFiles(arc.DataDirectory, "Storable*.json"))
                {
                    File.Copy(file, Path.Combine(backup, Path.GetFileName(file)), true);
                }
            }

            File.WriteAllText(
                Path.Combine(backup, "ABOUT.txt"),
                "Snapshot of Arc's small settings files made by ReArc Patcher before a patch.\r\n" +
                "The original Arc data directory was not modified.\r\n",
                TextUtil.Utf8NoBom);
            return backup;
        }

        private static List<string> EnumerateFilesSkippingReparse(string source)
        {
            List<string> files = new List<string>();
            Stack<string> pending = new Stack<string>();
            pending.Push(source);
            while (pending.Count > 0)
            {
                string dir = pending.Pop();
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    FileAttributes attr = File.GetAttributes(sub);
                    if ((attr & FileAttributes.ReparsePoint) == 0)
                    {
                        pending.Push(sub);
                    }
                }
                foreach (string file in Directory.GetFiles(dir))
                {
                    FileAttributes attr = File.GetAttributes(file);
                    if ((attr & FileAttributes.ReparsePoint) == 0)
                    {
                        files.Add(file);
                    }
                }
            }
            return files;
        }

        private static void CopyTreeWithProgress(
            string source, string destination, Action<int, string> report, out int filesCopied, out long bytesCopied)
        {
            List<string> files = EnumerateFilesSkippingReparse(source);
            long total = 0;
            foreach (string file in files)
            {
                try { total += new FileInfo(file).Length; }
                catch { }
            }
            if (total <= 0)
            {
                total = 1;
            }

            Directory.CreateDirectory(destination);
            long copied = 0;
            filesCopied = 0;
            bytesCopied = 0;
            int lastPercent = -1;
            int sourceRootLength = source.TrimEnd('\\', '/').Length;

            foreach (string file in files)
            {
                string relative = file.Substring(sourceRootLength).TrimStart('\\', '/');
                string target = Path.Combine(destination, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target, true);

                FileAttributes attrs = File.GetAttributes(file);
                if ((attrs & FileAttributes.ReadOnly) != 0)
                {
                    File.SetAttributes(target, File.GetAttributes(target) & ~FileAttributes.ReadOnly);
                }

                long length = new FileInfo(file).Length;
                copied += length;
                bytesCopied += length;
                filesCopied++;

                int percent = 3 + (int)Math.Min(89, copied * 89 / total);
                if (percent != lastPercent || (filesCopied % 50) == 0)
                {
                    lastPercent = percent;
                    report(percent, string.Format(
                        "Copying your Arc data... {0:N0} of {1:N0} MB", copied / 1048576.0, total / 1048576.0));
                }
            }
        }

        public static string ApplyShortcuts(PatchOptions options, PatchResult result, Action<int, string> report)
        {
            int modified = 0;
            int created = 0;
            int found = 0;
            List<string> failures = new List<string>();
            string backupDir = null;
            string timestamp = TextUtil.Timestamp();

            if (options.TakeShortcuts)
            {
                report(0, "Looking for existing Arc shortcuts...");
                List<ArcShortcutInfo> shortcuts = FindArcShortcuts();
                found = shortcuts.Count;
                if (found > 0)
                {
                    backupDir = Path.Combine(BackupStore.Root, "Shortcuts-" + timestamp);
                    Directory.CreateDirectory(backupDir);
                    int index = 0;
                    foreach (ArcShortcutInfo shortcut in shortcuts)
                    {
                        index++;
                        try
                        {
                            string backupPath = Path.Combine(
                                backupDir, index.ToString("00") + "_" + Path.GetFileName(shortcut.Path));
                            File.Copy(shortcut.Path, backupPath, true);
                            RecordShortcut(shortcut.Path, backupPath, false);
                            RetargetShortcut(shortcut.Path, result.RuntimePath, result.InstallDirectory);
                            modified++;
                            report(50, "Updated Arc shortcut: " + Path.GetFileNameWithoutExtension(shortcut.Path));
                        }
                        catch (Exception ex)
                        {
                            failures.Add(shortcut.Path + ": " + ex.Message);
                        }
                    }
                }
            }

            if (options.CreateStartMenuShortcut)
            {
                try
                {
                    string programs = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
                    Directory.CreateDirectory(programs);
                    string newShortcut = Path.Combine(programs, "Arc (ReArc).lnk");
                    RetargetShortcut(newShortcut, result.RuntimePath, result.InstallDirectory);
                    RecordShortcut(newShortcut, null, true);
                    created++;
                    report(85, "Created Start Menu shortcut: Arc (ReArc)");
                }
                catch (Exception ex)
                {
                    failures.Add("Start Menu shortcut: " + ex.Message);
                }
            }

            StringBuilder summary = new StringBuilder();
            if (options.TakeShortcuts)
            {
                if (modified > 0)
                {
                    summary.AppendFormat("{0} existing Arc shortcut{1} now launch ReArc.", modified, modified == 1 ? "" : "s");
                }
                else if (found == 0)
                {
                    int already = CountReArcShortcuts(result.RuntimePath);
                    if (already > 0)
                    {
                        summary.AppendFormat(
                            "{0} existing Arc shortcut{1} already launch ReArc.", already, already == 1 ? "" : "s");
                    }
                    else
                    {
                        summary.Append("No existing Arc shortcuts were found to update.");
                    }
                }
                else
                {
                    summary.Append("Existing Arc shortcuts were found but could not all be updated.");
                }
            }
            else
            {
                summary.Append("Existing Arc shortcuts were left unchanged.");
            }

            if (created > 0)
            {
                if (summary.Length > 0) summary.Append(" ");
                summary.Append("Added 'Arc (ReArc)' to the Start Menu.");
            }
            if (failures.Count > 0)
            {
                if (summary.Length > 0) summary.Append(" ");
                summary.AppendFormat("{0} shortcut operation(s) failed: {1}", failures.Count, string.Join(" | ", failures.ToArray()));
            }

            summary.Append(" The original Arc app-list entry still opens stock Arc.");
            result.ShortcutSummary = summary.ToString();
            report(100, "Shortcuts updated.");
            return summary.ToString();
        }

        private static int CountReArcShortcuts(string runtimePath)
        {
            int count = 0;
            foreach (string root in ShortcutRoots())
            {
                string[] files;
                try { files = Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories); }
                catch { continue; }
                foreach (string file in files)
                {
                    try
                    {
                        string target;
                        string args;
                        ReadShortcut(file, out target, out args);
                        if (string.Equals(target, runtimePath, StringComparison.OrdinalIgnoreCase) &&
                            (args ?? "").IndexOf("--run", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            count++;
                        }
                    }
                    catch { }
                }
            }
            return count;
        }

        private static List<string> ShortcutRoots()
        {
            List<string> roots = new List<string>();
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            roots.Add(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"));
            return roots.Where(delegate(string s) { return !string.IsNullOrEmpty(s) && Directory.Exists(s); })
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static List<ArcShortcutInfo> FindArcShortcuts()
        {
            List<ArcShortcutInfo> result = new List<ArcShortcutInfo>();
            foreach (string root in ShortcutRoots())
            {
                string[] files;
                try { files = Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories); }
                catch { continue; }

                foreach (string file in files)
                {
                    try
                    {
                        string target;
                        string args;
                        ReadShortcut(file, out target, out args);
                        if (IsArcShortcut(file, target, args))
                        {
                            result.Add(new ArcShortcutInfo { Path = file, TargetPath = target, Arguments = args });
                        }
                    }
                    catch
                    {
                        // Ignore unreadable shortcuts in unrelated directories.
                    }
                }
            }
            return result;
        }

        private static bool IsArcShortcut(string shortcutPath, string target, string args)
        {
            target = target ?? "";
            args = args ?? "";
            if (target.IndexOf("ReArc", StringComparison.OrdinalIgnoreCase) >= 0 ||
                args.IndexOf("ReArc", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            bool targetIsArc = target.EndsWith("\\Arc.exe", StringComparison.OrdinalIgnoreCase) ||
                               target.IndexOf("\\WindowsApps\\Arc.exe", StringComparison.OrdinalIgnoreCase) >= 0;
            bool argsAreArc = args.IndexOf("TheBrowserCompany.Arc", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              args.IndexOf("\\Arc.exe", StringComparison.OrdinalIgnoreCase) >= 0;
            string stem = Path.GetFileNameWithoutExtension(shortcutPath);
            bool nameIsArc = string.Equals(stem, "Arc", StringComparison.OrdinalIgnoreCase) ||
                             stem.StartsWith("Arc ", StringComparison.OrdinalIgnoreCase);
            return targetIsArc || argsAreArc || (nameIsArc && target.Length == 0);
        }

        private static object NewShell()
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null)
            {
                throw new InvalidOperationException("Windows Script Host shortcut support is not available.");
            }
            return Activator.CreateInstance(shellType);
        }

        private static void ReadShortcut(string path, out string target, out string args)
        {
            dynamic shell = NewShell();
            dynamic shortcut = shell.CreateShortcut(path);
            target = Convert.ToString(shortcut.TargetPath);
            args = Convert.ToString(shortcut.Arguments);
        }

        private static void RetargetShortcut(string path, string runtimePath, string runtimeDirectory)
        {
            dynamic shell = NewShell();
            dynamic shortcut = shell.CreateShortcut(path);
            shortcut.TargetPath = runtimePath;
            shortcut.Arguments = "--run";
            shortcut.WorkingDirectory = runtimeDirectory;
            shortcut.IconLocation = runtimePath + ",0";
            shortcut.Description = "Launch Arc with ReArc";
            shortcut.WindowStyle = 1;
            shortcut.Save();
        }

        private static Dictionary<string, ShortcutEntry> LoadShortcutManifest()
        {
            Dictionary<string, ShortcutEntry> entries =
                new Dictionary<string, ShortcutEntry>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(Paths.ShortcutManifestPath))
            {
                return entries;
            }

            foreach (string raw in File.ReadAllLines(Paths.ShortcutManifestPath))
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string[] parts = raw.Split('|');
                try
                {
                    if (parts.Length == 2 && parts[0] == "NEW")
                    {
                        string path = TextUtil.Base64Decode(parts[1]);
                        entries[path] = new ShortcutEntry { Path = path, IsNew = true };
                    }
                    else if (parts.Length == 3 && parts[0] == "MOD")
                    {
                        string path = TextUtil.Base64Decode(parts[1]);
                        string backup = TextUtil.Base64Decode(parts[2]);
                        entries[path] = new ShortcutEntry { Path = path, BackupPath = backup, IsNew = false };
                    }
                }
                catch
                {
                    // Ignore a malformed line rather than risking an unrelated file.
                }
            }
            return entries;
        }

        private static void SaveShortcutManifest(Dictionary<string, ShortcutEntry> entries)
        {
            List<string> lines = new List<string>();
            foreach (ShortcutEntry entry in entries.Values.OrderBy(delegate(ShortcutEntry e) { return e.Path; }))
            {
                if (entry.IsNew)
                {
                    lines.Add("NEW|" + TextUtil.Base64Encode(entry.Path));
                }
                else
                {
                    lines.Add("MOD|" + TextUtil.Base64Encode(entry.Path) + "|" +
                              TextUtil.Base64Encode(entry.BackupPath));
                }
            }
            Directory.CreateDirectory(Paths.InstallDirectory);
            File.WriteAllLines(Paths.ShortcutManifestPath, lines.ToArray(), TextUtil.Utf8NoBom);
        }

        private static void RecordShortcut(string path, string backupPath, bool isNew)
        {
            Dictionary<string, ShortcutEntry> entries = LoadShortcutManifest();
            entries[path] = new ShortcutEntry { Path = path, BackupPath = backupPath, IsNew = isNew };
            SaveShortcutManifest(entries);
        }

        public static string UndoShortcuts(out int restored, out int removed)
        {
            restored = 0;
            removed = 0;
            if (!File.Exists(Paths.ShortcutManifestPath))
            {
                return "There are no ReArc shortcut changes to undo.";
            }
            if (Process.GetProcessesByName("Arc").Length > 0)
            {
                throw new InvalidOperationException("Arc is running. Close every Arc window before undoing.");
            }

            Dictionary<string, ShortcutEntry> entries = LoadShortcutManifest();
            List<string> failures = new List<string>();
            foreach (ShortcutEntry entry in entries.Values)
            {
                try
                {
                    if (entry.IsNew)
                    {
                        if (File.Exists(entry.Path))
                        {
                            File.Delete(entry.Path);
                            removed++;
                        }
                    }
                    else
                    {
                        if (!File.Exists(entry.BackupPath))
                        {
                            failures.Add("Missing backup for " + entry.Path);
                            continue;
                        }
                        Directory.CreateDirectory(Path.GetDirectoryName(entry.Path));
                        File.Copy(entry.BackupPath, entry.Path, true);
                        restored++;
                    }
                }
                catch (Exception ex)
                {
                    failures.Add(entry.Path + ": " + ex.Message);
                }
            }

            if (failures.Count == 0)
            {
                File.Delete(Paths.ShortcutManifestPath);
            }

            string message = string.Format(
                "Restored {0} original Arc shortcut{1} and removed {2} ReArc-created shortcut{3}.",
                restored, restored == 1 ? "" : "s", removed, removed == 1 ? "" : "s");
            if (failures.Count > 0)
            {
                message += " Some entries could not be restored: " + string.Join(" | ", failures.ToArray());
            }
            return message;
        }
    }

    internal static class RuntimeLauncher
    {
        public static bool HasHttpUrl(string[] args)
        {
            foreach (string arg in args)
            {
                if (arg != null &&
                    (arg.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                     arg.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
            return false;
        }

        public static int Run(string[] args)
        {
            try
            {
                Dictionary<string, string> state = StateStore.Read();
                if (state.Count == 0)
                {
                    MessageBox.Show("Run ReArc Patcher before launching through this shortcut.", "ReArc",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 1;
                }

                // Fast path: the patcher stores the validated Arc executable and version
                // in state.ini, avoiding a PowerShell Appx lookup on every launch.
                ArcInstall arc = null;
                string cachedExe = StateStore.Get(state, "arcExe", "");
                string cachedVersion = StateStore.Get(state, "arcVersion", "");
                if (!string.IsNullOrEmpty(cachedExe) &&
                    string.Equals(cachedVersion, ArcLocator.SupportedVersion, StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(cachedExe))
                {
                    arc = new ArcInstall { ExePath = cachedExe, Version = cachedVersion };
                }
                else
                {
                    arc = ArcLocator.Find();
                    if (arc == null)
                    {
                        MessageBox.Show("The installed Arc package was not found.", "ReArc",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return 1;
                    }
                    if (!arc.IsSupported)
                    {
                        MessageBox.Show("ReArc Patcher was validated for Arc " + ArcLocator.SupportedVersion +
                                        ", but Arc " + arc.Version + " is installed.", "ReArc",
                            MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return 1;
                    }
                }

                string profileName = StateStore.Get(state, "profile", "Profile");
                string installFull = Path.GetFullPath(Paths.InstallDirectory).TrimEnd('\\') + "\\";
                string profile = Path.GetFullPath(Path.Combine(Paths.InstallDirectory, profileName));
                if (!profile.StartsWith(installFull, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("The configured ReArc profile is outside the ReArc install directory.");
                }

                Directory.CreateDirectory(profile);
                string auth = Path.Combine(profile, "StorableAuthState.json");
                if (!File.Exists(auth))
                {
                    if (File.Exists(Paths.SeedAuthPath))
                    {
                        File.Copy(Paths.SeedAuthPath, auth, true);
                    }
                    else
                    {
                        File.WriteAllText(auth, PatchEngine.SeedJson, TextUtil.Utf8NoBom);
                    }
                }

                string startUrl = StateStore.Get(state, "startUrl", "https://www.google.com/");
                int debugPort = 0;
                for (int i = 0; i < args.Length; i++)
                {
                    string arg = args[i] ?? "";
                    if (arg.StartsWith("--debug-port=", StringComparison.OrdinalIgnoreCase))
                    {
                        int.TryParse(arg.Substring("--debug-port=".Length), out debugPort);
                    }
                    else if (arg.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                             arg.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    {
                        // Flow Launcher passes a search URL as the argument when using
                        // ReArc as its custom browser. Use it instead of the home page.
                        startUrl = arg;
                    }
                }

                Uri uri;
                if (!Uri.TryCreate(startUrl, UriKind.Absolute, out uri) ||
                    (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    startUrl = "https://www.google.com/";
                }

                string argLine = string.Format(
                    "\"--user-data-dir={0}\" -customApplicationDataBaseURLPath \"{1}\" -transientFeatureFlagOverrides \"{2}\" " +
                    "--onboarding-skip-wizard --onboarding-force-complete --new-window \"{3}\"",
                    Path.Combine(profile, "User Data"), profile, PatchEngine.Overrides, startUrl);
                if (debugPort > 0)
                {
                    argLine += " --remote-debugging-port=" + debugPort.ToString(CultureInfo.InvariantCulture);
                }

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = arc.ExePath,
                    Arguments = argLine,
                    WorkingDirectory = profile,
                    UseShellExecute = false
                };
                Process.Start(psi);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show("ReArc could not launch Arc.\r\n\r\n" + ex.Message, "ReArc",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }
    }

    internal static class FlowLauncherIntegration
    {
        public static string SettingsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"FlowLauncher\Settings\Settings.json");
            }
        }

        public static bool IsAvailable
        {
            get { return File.Exists(SettingsPath); }
        }

        public static Process[] RunningProcesses()
        {
            return Process.GetProcessesByName("Flow.Launcher");
        }

        public static string FindExecutable()
        {
            Process[] running = RunningProcesses();
            foreach (Process process in running)
            {
                try
                {
                    string path = process.MainModule.FileName;
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        return path;
                    }
                }
                catch { }
            }

            string local = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FlowLauncher");
            string direct = Path.Combine(local, "Flow.Launcher.exe");
            if (File.Exists(direct)) return direct;

            if (Directory.Exists(local))
            {
                DirectoryInfo[] appDirs;
                try { appDirs = new DirectoryInfo(local).GetDirectories("app-*"); }
                catch { appDirs = new DirectoryInfo[0]; }
                foreach (DirectoryInfo dir in appDirs.OrderByDescending(
                    delegate(DirectoryInfo d) { return d.LastWriteTimeUtc; }))
                {
                    string candidate = Path.Combine(dir.FullName, "Flow.Launcher.exe");
                    if (File.Exists(candidate)) return candidate;
                }
            }

            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] fallbacks = new string[]
            {
                Path.Combine(programFiles, "FlowLauncher", "Flow.Launcher.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Programs\FlowLauncher\Flow.Launcher.exe")
            };
            foreach (string candidate in fallbacks)
            {
                if (File.Exists(candidate)) return candidate;
            }
            return "";
        }

        public static bool IsRunning(out string executablePath)
        {
            executablePath = FindExecutable();
            return RunningProcesses().Length > 0;
        }

        public static string StopForSettingsWrite()
        {
            string exe = FindExecutable();
            foreach (Process process in RunningProcesses())
            {
                try
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }
                catch { }
            }
            return exe;
        }

        public static void StartAgain(string executablePath)
        {
            if (string.IsNullOrEmpty(executablePath) || !File.Exists(executablePath))
            {
                return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = executablePath,
                    WorkingDirectory = Path.GetDirectoryName(executablePath),
                    UseShellExecute = true
                };
                Process.Start(psi);
            }
            catch { }
        }

        public static string Apply(string installDirectory, string runtimePath, Action<int, string> report)
        {
            if (!IsAvailable)
            {
                throw new InvalidOperationException("Flow Launcher settings were not found.");
            }
            if (RunningProcesses().Length > 0)
            {
                throw new InvalidOperationException(
                    "Flow Launcher is running. Exit Flow Launcher before applying its browser setting.");
            }

            string original = File.ReadAllText(SettingsPath);
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            Dictionary<string, object> root = serializer.Deserialize<Dictionary<string, object>>(original);
            object rawList;
            if (root == null || !root.TryGetValue("CustomBrowserList", out rawList) ||
                rawList == null || rawList is string || !(rawList is System.Collections.IEnumerable))
            {
                throw new InvalidOperationException("Flow Launcher's settings do not contain a custom browser list.");
            }

            List<object> browsers = new List<object>();
            foreach (object item in (System.Collections.IEnumerable)rawList)
            {
                browsers.Add(item);
            }
            int arcIndex = -1;
            for (int i = 0; i < browsers.Count; i++)
            {
                Dictionary<string, object> browser = browsers[i] as Dictionary<string, object>;
                if (browser == null) continue;
                object rawName;
                if (browser.TryGetValue("Name", out rawName) &&
                    string.Equals(Convert.ToString(rawName), "Arc", StringComparison.OrdinalIgnoreCase))
                {
                    arcIndex = i;
                    browser["Path"] = runtimePath;
                    browser["Editable"] = true;
                    break;
                }
            }

            if (arcIndex < 0)
            {
                Dictionary<string, object> arc = new Dictionary<string, object>();
                arc["Name"] = "Arc";
                arc["Path"] = runtimePath;
                arc["PrivateArg"] = "";
                arc["EnablePrivate"] = false;
                arc["OpenInTab"] = true;
                arc["Editable"] = true;
                browsers.Add(arc);
                arcIndex = browsers.Count - 1;
            }

            root["CustomBrowserList"] = browsers.ToArray();
            root["CustomBrowserIndex"] = arcIndex;

            string backupDir = Path.Combine(BackupStore.Root, "FlowLauncher-" + TextUtil.Timestamp());
            Directory.CreateDirectory(backupDir);
            File.Copy(SettingsPath, Path.Combine(backupDir, "Settings.json"), true);
            string settingsBak = SettingsPath + ".bak";
            if (File.Exists(settingsBak))
            {
                try { File.Copy(settingsBak, Path.Combine(backupDir, "Settings.json.bak"), true); }
                catch { }
            }

            File.WriteAllText(SettingsPath, serializer.Serialize(root), TextUtil.Utf8NoBom);
            report(100, "Flow Launcher web searches now open ReArc.");
            return "Flow Launcher web searches now open ReArc.";
        }
    }

    internal static class CommandLine
    {
        private static bool HasFlag(string[] args, string flag)
        {
            return args.Any(delegate(string s) { return string.Equals(s, flag, StringComparison.OrdinalIgnoreCase); });
        }

        private static string GetOption(string[] args, string prefix, string fallback)
        {
            foreach (string arg in args)
            {
                if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return arg.Substring(prefix.Length);
                }
            }
            return fallback;
        }

        private static void Log(string text)
        {
            try
            {
                Directory.CreateDirectory(Paths.InstallDirectory);
                File.AppendAllText(Paths.LogPath,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "] " +
                    text + Environment.NewLine, TextUtil.Utf8NoBom);
            }
            catch { }
        }

        public static int Apply(string[] args)
        {
            string flowExe = "";
            bool flowWasRunning = false;
            try
            {
                ArcInstall arc = ArcLocator.Find();
                if (arc == null) throw new InvalidOperationException("Arc was not found.");
                PatchOptions options = new PatchOptions
                {
                    Mode = GetOption(args, "--mode=", "copy").ToLowerInvariant(),
                    StartUrl = GetOption(args, "--url=", "https://www.google.com/"),
                    TakeShortcuts = HasFlag(args, "--take-shortcuts"),
                    CreateStartMenuShortcut = HasFlag(args, "--start-menu"),
                    Backup = HasFlag(args, "--backup"),
                    ConfigureFlowLauncher = HasFlag(args, "--flow-launcher"),
                    ArcExe = arc.ExePath,
                    ArcVersion = arc.Version,
                    ArcDataDirectory = arc.DataDirectory
                };

                if (options.ConfigureFlowLauncher && FlowLauncherIntegration.IsRunning(out flowExe))
                {
                    flowExe = FlowLauncherIntegration.StopForSettingsWrite();
                    flowWasRunning = true;
                }

                PatchResult result = PatchEngine.ApplyFiles(options, delegate(int p, string m) { });
                string summary = PatchEngine.ApplyShortcuts(options, result, delegate(int p, string m) { });
                if (options.ConfigureFlowLauncher)
                {
                    summary += " " + FlowLauncherIntegration.Apply(
                        result.InstallDirectory, result.RuntimePath, delegate(int p, string m) { });
                }
                Log("APPLY OK: " + summary + " Profile=" + result.ProfileDirectory);
                return 0;
            }
            catch (Exception ex)
            {
                Log("APPLY FAILED: " + ex);
                return 1;
            }
            finally
            {
                if (flowWasRunning)
                {
                    FlowLauncherIntegration.StartAgain(flowExe);
                }
            }
        }

        public static int Undo(string[] args)
        {
            try
            {
                int restored;
                int removed;
                string message = PatchEngine.UndoShortcuts(out restored, out removed);
                Log("UNDO: " + message);
                return 0;
            }
            catch (Exception ex)
            {
                Log("UNDO FAILED: " + ex);
                return 1;
            }
        }
    }

    internal sealed class BackupManagerForm : Form
    {
        private readonly TextBox pathBox;
        private readonly ListView backupList;
        private readonly Label summaryLabel;
        private readonly Button restoreButton;
        private readonly Button deleteButton;

        public BackupManagerForm()
        {
            Text = "ReArc Backups and Recovery";
            ClientSize = new Size(840, 588);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.FromArgb(245, 246, 250);
            Font = new Font("Segoe UI", 9F);

            Label title = new Label();
            title.Text = "Backups and recovery";
            title.Font = new Font("Segoe UI", 17F, FontStyle.Bold);
            title.ForeColor = Color.FromArgb(32, 30, 60);
            title.AutoSize = true;
            title.Location = new Point(22, 16);
            Controls.Add(title);

            Label intro = new Label();
            intro.Text = "These are small settings snapshots, not the 2 GB ReArc profile copy. Choose where future backups go, restore a snapshot, or delete old ones.";
            intro.ForeColor = Color.FromArgb(80, 84, 104);
            intro.AutoSize = true;
            intro.Location = new Point(24, 52);
            Controls.Add(intro);

            Label pathLabel = new Label();
            pathLabel.Text = "Backup location:";
            pathLabel.AutoSize = true;
            pathLabel.Location = new Point(24, 88);
            Controls.Add(pathLabel);

            pathBox = new TextBox();
            pathBox.Location = new Point(126, 84);
            pathBox.Size = new Size(558, 26);
            Controls.Add(pathBox);

            Button browse = MakeButton("Browse...", new Point(694, 82), new Size(118, 30), false);
            browse.Click += BrowseClick;
            Controls.Add(browse);

            Button saveLocation = MakeButton("Save location", new Point(24, 120), new Size(132, 30), true);
            saveLocation.Click += SaveLocationClick;
            Controls.Add(saveLocation);

            Button resetLocation = MakeButton("Use default", new Point(164, 120), new Size(118, 30), false);
            resetLocation.Click += ResetLocationClick;
            Controls.Add(resetLocation);

            Button openFolder = MakeButton("Open folder", new Point(290, 120), new Size(118, 30), false);
            openFolder.Click += OpenFolderClick;
            Controls.Add(openFolder);

            Button refresh = MakeButton("Refresh", new Point(416, 120), new Size(100, 30), false);
            refresh.Click += delegate(object sender, EventArgs e) { ReloadList(); };
            Controls.Add(refresh);

            summaryLabel = new Label();
            summaryLabel.AutoSize = true;
            summaryLabel.ForeColor = Color.FromArgb(80, 84, 104);
            summaryLabel.Location = new Point(24, 164);
            Controls.Add(summaryLabel);

            backupList = new ListView();
            backupList.Location = new Point(24, 188);
            backupList.Size = new Size(790, 280);
            backupList.View = View.Details;
            backupList.FullRowSelect = true;
            backupList.MultiSelect = true;
            backupList.HideSelection = false;
            backupList.Columns.Add("Backup", 300);
            backupList.Columns.Add("Kind", 150);
            backupList.Columns.Add("Size", 105);
            backupList.Columns.Add("Created", 190);
            backupList.SelectedIndexChanged += delegate(object sender, EventArgs e) { UpdateButtons(); };
            Controls.Add(backupList);

            Label note = new Label();
            note.Text = "Restore is automatic for Flow Launcher and Arc settings snapshots. Shortcut backups are restored by 'Undo shortcut changes' on the main window.\r\n" +
                        "Deleting a 'Shortcuts-' backup can make that Undo unavailable. Changing the location affects future backups only.";
            note.ForeColor = Color.FromArgb(105, 75, 25);
            note.Location = new Point(24, 476);
            note.Size = new Size(792, 42);
            Controls.Add(note);

            restoreButton = MakeButton("Restore selected", new Point(24, 530), new Size(170, 38), true);
            restoreButton.Click += RestoreClick;
            Controls.Add(restoreButton);

            deleteButton = MakeButton("Delete selected", new Point(204, 530), new Size(160, 38), false);
            deleteButton.Click += DeleteClick;
            Controls.Add(deleteButton);

            Button close = MakeButton("Close", new Point(712, 530), new Size(102, 38), false);
            close.Click += delegate(object sender, EventArgs e) { Close(); };
            Controls.Add(close);

            Load += delegate(object sender, EventArgs e) { ReloadList(); };
        }

        private Button MakeButton(string text, Point location, Size size, bool primary)
        {
            Button button = new Button();
            button.Text = text;
            button.Location = location;
            button.Size = size;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(207, 195, 230);
            button.Cursor = Cursors.Hand;
            button.BackColor = primary ? Color.FromArgb(105, 45, 210) : Color.White;
            button.ForeColor = primary ? Color.White : Color.FromArgb(45, 50, 72);
            button.Font = new Font("Segoe UI", 9F, primary ? FontStyle.Bold : FontStyle.Regular);
            button.UseVisualStyleBackColor = false;
            return button;
        }

        private static string KindFromName(string folderName)
        {
            if (folderName.StartsWith("Arc-settings-", StringComparison.OrdinalIgnoreCase)) return "Arc settings snapshot";
            if (folderName.StartsWith("FlowLauncher-", StringComparison.OrdinalIgnoreCase)) return "Flow Launcher snapshot";
            if (folderName.StartsWith("Shortcuts-", StringComparison.OrdinalIgnoreCase)) return "Shortcuts";
            return "";
        }

        private void ReloadList()
        {
            string root = BackupStore.Root;
            pathBox.Text = root;
            backupList.Items.Clear();
            long totalBytes = 0;
            int count = 0;
            if (Directory.Exists(root))
            {
                DirectoryInfo[] dirs;
                try { dirs = new DirectoryInfo(root).GetDirectories(); }
                catch { dirs = new DirectoryInfo[0]; }
                foreach (DirectoryInfo dir in dirs.OrderByDescending(
                    delegate(DirectoryInfo d) { return d.LastWriteTimeUtc; }))
                {
                    string kind = KindFromName(dir.Name);
                    if (kind.Length == 0) continue;
                    long size = BackupStore.DirectorySize(dir.FullName);
                    totalBytes += size;
                    count++;
                    ListViewItem item = new ListViewItem(dir.Name);
                    item.SubItems.Add(kind);
                    item.SubItems.Add(FormatSize(size));
                    item.SubItems.Add(dir.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                    item.Tag = dir.FullName;
                    backupList.Items.Add(item);
                }
            }
            summaryLabel.Text = count == 0
                ? "No ReArc backup snapshots found in this folder."
                : string.Format("{0} snapshot{1}, {2} total", count, count == 1 ? "" : "s", FormatSize(totalBytes));
            UpdateButtons();
        }

        private static string FormatSize(long bytes)
        {
            if (bytes >= 1073741824) return (bytes / 1073741824.0).ToString("0.00") + " GB";
            if (bytes >= 1048576) return (bytes / 1048576.0).ToString("0.0") + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return bytes + " B";
        }

        private void UpdateButtons()
        {
            int selected = backupList.SelectedItems.Count;
            deleteButton.Enabled = selected > 0;
            restoreButton.Enabled = selected == 1;
            if (selected == 1)
            {
                string kind = backupList.SelectedItems[0].SubItems[1].Text;
                if (kind == "Shortcuts")
                {
                    restoreButton.Enabled = false;
                }
            }
        }

        private void BrowseClick(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Choose a folder for future ReArc backups";
                dialog.ShowNewFolderButton = true;
                dialog.SelectedPath = pathBox.Text;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    pathBox.Text = dialog.SelectedPath;
                }
            }
        }

        private void SaveLocationClick(object sender, EventArgs e)
        {
            try
            {
                BackupStore.SetRoot(pathBox.Text);
                ReloadList();
                MessageBox.Show(this, "Future backups will be saved to:\r\n" + BackupStore.Root +
                    "\r\n\r\nExisting backups in other folders were not moved.", "Backups",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "The backup location could not be saved.\r\n\r\n" + ex.Message,
                    "Backups", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ResetLocationClick(object sender, EventArgs e)
        {
            try
            {
                BackupStore.ResetRoot();
                ReloadList();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "The default backup location could not be restored.\r\n\r\n" + ex.Message,
                    "Backups", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenFolderClick(object sender, EventArgs e)
        {
            try
            {
                string root = BackupStore.Root;
                Directory.CreateDirectory(root);
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + root + "\"",
                    UseShellExecute = true
                };
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "The backup folder could not be opened.\r\n\r\n" + ex.Message,
                    "Backups", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DeleteClick(object sender, EventArgs e)
        {
            if (backupList.SelectedItems.Count == 0) return;
            List<ListViewItem> selected = new List<ListViewItem>();
            foreach (ListViewItem item in backupList.SelectedItems) selected.Add(item);
            long bytes = 0;
            bool hasShortcut = false;
            foreach (ListViewItem item in selected)
            {
                bytes += BackupStore.DirectorySize(Convert.ToString(item.Tag));
                if (item.SubItems[1].Text == "Shortcuts") hasShortcut = true;
            }
            string message = string.Format(
                "Permanently delete {0} selected backup snapshot{1} ({2})?\r\n\r\nThis cannot be undone.",
                selected.Count, selected.Count == 1 ? "" : "s", FormatSize(bytes));
            if (hasShortcut)
            {
                message += "\r\n\r\nOne or more are shortcut backups used by 'Undo shortcut changes'. " +
                           "Deleting them can make that Undo fail.";
            }
            if (MessageBox.Show(this, message, "Delete ReArc backups", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }
            List<string> failures = new List<string>();
            UseWaitCursor = true;
            foreach (ListViewItem item in selected)
            {
                try { Directory.Delete(Convert.ToString(item.Tag), true); }
                catch (Exception ex) { failures.Add(Path.GetFileName(Convert.ToString(item.Tag)) + ": " + ex.Message); }
            }
            UseWaitCursor = false;
            ReloadList();
            if (failures.Count > 0)
            {
                MessageBox.Show(this, "Some backups could not be deleted:\r\n\r\n" + string.Join("\r\n", failures.ToArray()),
                    "Backups", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void RestoreClick(object sender, EventArgs e)
        {
            if (backupList.SelectedItems.Count != 1) return;
            ListViewItem item = backupList.SelectedItems[0];
            string folder = Convert.ToString(item.Tag);
            string kind = item.SubItems[1].Text;
            if (kind == "Flow Launcher snapshot")
            {
                RestoreFlowSettings(folder);
            }
            else if (kind == "Arc settings snapshot")
            {
                RestoreArcSettings(folder);
            }
        }

        private void RestoreFlowSettings(string folder)
        {
            string source = Path.Combine(folder, "Settings.json");
            if (!File.Exists(source))
            {
                MessageBox.Show(this, "The selected snapshot has no Flow Launcher Settings.json.",
                    "Restore Flow Launcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this,
                    "Restore Flow Launcher's browser settings from this snapshot?\r\n\r\n" +
                    "Flow Launcher will be closed before the restore and reopened afterwards.",
                    "Restore Flow Launcher", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            string flowExe = FlowLauncherIntegration.FindExecutable();
            bool wasRunning = FlowLauncherIntegration.RunningProcesses().Length > 0;
            string error = null;
            try
            {
                if (wasRunning) flowExe = FlowLauncherIntegration.StopForSettingsWrite();
                File.Copy(source, FlowLauncherIntegration.SettingsPath, true);
                string sourceBak = Path.Combine(folder, "Settings.json.bak");
                if (File.Exists(sourceBak))
                {
                    File.Copy(sourceBak, FlowLauncherIntegration.SettingsPath + ".bak", true);
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                if (wasRunning) FlowLauncherIntegration.StartAgain(flowExe);
            }

            if (error == null)
            {
                MessageBox.Show(this, "Flow Launcher settings restored and Flow Launcher restarted.",
                    "Backups", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(this, "Flow Launcher settings could not be restored.\r\n\r\n" + error,
                    "Backups", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RestoreArcSettings(string folder)
        {
            if (Process.GetProcessesByName("Arc").Length > 0)
            {
                MessageBox.Show(this, "Close every Arc window before restoring Arc settings.",
                    "Restore Arc settings", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            ArcInstall arc = ArcLocator.Find();
            if (arc == null || string.IsNullOrEmpty(arc.DataDirectory))
            {
                MessageBox.Show(this, "The original Arc data folder could not be found.",
                    "Restore Arc settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (MessageBox.Show(this,
                    "Copy the saved Storable*.json files and company.thebrowser.arc.plist back to your original Arc data locations?\r\n\r\n" +
                    "This does not change the ReArc profile.",
                    "Restore Arc settings", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            List<string> failures = new List<string>();
            try
            {
                foreach (string file in Directory.GetFiles(folder, "Storable*.json"))
                {
                    try { File.Copy(file, Path.Combine(arc.DataDirectory, Path.GetFileName(file)), true); }
                    catch (Exception ex) { failures.Add(Path.GetFileName(file) + ": " + ex.Message); }
                }
                string savedPlist = Path.Combine(folder, "company.thebrowser.arc.plist");
                string livePlist = Path.Combine(Path.GetDirectoryName(arc.DataDirectory), "company.thebrowser.arc.plist");
                if (File.Exists(savedPlist))
                {
                    try { File.Copy(savedPlist, livePlist, true); }
                    catch (Exception ex) { failures.Add("company.thebrowser.arc.plist: " + ex.Message); }
                }
            }
            catch (Exception ex)
            {
                failures.Add(ex.Message);
            }

            if (failures.Count == 0)
            {
                MessageBox.Show(this, "Arc settings snapshot restored to the original Arc data locations.",
                    "Backups", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(this, "Some Arc settings files could not be restored:\r\n\r\n" +
                    string.Join("\r\n", failures.ToArray()), "Backups", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    internal sealed class PatcherForm : Form
    {
        private readonly string installDirectory = Paths.InstallDirectory;
        private ArcInstall arc;
        private bool existingProfile;
        private BackgroundWorker worker;
        private PatchOptions runningOptions;
        private bool runningFlowWasStopped;
        private string runningFlowExe = "";

        private Label arcInfo;
        private RadioButton keepRadio;
        private RadioButton copyRadio;
        private RadioButton cleanRadio;
        private TextBox urlBox;
        private CheckBox shortcutCheck;
        private CheckBox startMenuCheck;
        private CheckBox flowCheck;
        private CheckBox backupCheck;
        private ProgressBar progressBar;
        private Label progressLabel;
        private Button patchButton;
        private Button launchButton;
        private Button undoButton;
        private Button backupButton;
        private Button closeButton;

        private static readonly Color Ink = Color.FromArgb(31, 35, 68);
        private static readonly Color Muted = Color.FromArgb(81, 90, 116);

        private static Label AddLabel(Control parent, string text, int x, int y, Color color)
        {
            Label label = new Label();
            label.Text = text;
            label.AutoSize = true;
            label.ForeColor = color;
            label.BackColor = Color.Transparent;
            label.Location = new Point(x, y);
            parent.Controls.Add(label);
            return label;
        }

        private Panel AddSection(string title)
        {
            Panel panel = new Panel();
            panel.Bounds = new Rectangle(24, 171, 772, 288);
            panel.BackColor = Color.White;
            Controls.Add(panel);
            Label heading = AddLabel(panel, title, 18, 12, Ink);
            heading.Font = new Font("Segoe UI", 15F, FontStyle.Bold);
            return panel;
        }

        private static CheckBox AddOption(Panel panel, string text, int top)
        {
            CheckBox option = new CheckBox();
            option.Bounds = new Rectangle(22, top, 728, 26);
            option.Text = text;
            option.Checked = true;
            panel.Controls.Add(option);
            return option;
        }

        private static RadioButton AddProfile(Panel panel, string text, int top)
        {
            RadioButton choice = new RadioButton();
            choice.Bounds = new Rectangle(22, top, 728, 26);
            choice.Text = text;
            panel.Controls.Add(choice);
            return choice;
        }

        public PatcherForm()
        {
            SuspendLayout();
            Text = "ReArc Patcher";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(246, 241, 255);
            ForeColor = Ink;
            Font = new Font("Segoe UI", 10F);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScroll = true;
            ClientSize = new Size(820, 616);

            Panel header = new Panel();
            header.Bounds = new Rectangle(0, 0, 820, 96);
            header.BackColor = Color.FromArgb(26, 10, 54);
            Stream iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ReArc.ico");
            Icon headerIcon = new Icon(iconStream, 128, 128);
            header.Disposed += delegate
            {
                headerIcon.Dispose();
                iconStream.Dispose();
            };
            header.Paint += delegate(object sender, PaintEventArgs pe)
            {
                using (LinearGradientBrush brush = new LinearGradientBrush(
                    header.ClientRectangle, Color.FromArgb(22, 9, 47), Color.FromArgb(83, 22, 123), 0F))
                {
                    pe.Graphics.FillRectangle(brush, header.ClientRectangle);
                }
                int side = header.Height * 52 / 86;
                pe.Graphics.DrawIcon(headerIcon, new Rectangle(header.Width / 32, (header.Height - side) / 2, side, side));
                Graphics g = pe.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform(header.Width / 820F, header.Height / 96F);
                g.TranslateTransform(742, 48);
                using (Pen orbit = new Pen(Color.MediumPurple, 2))
                {
                    g.RotateTransform(-18);
                    g.DrawEllipse(orbit, -54, -15, 108, 30);
                    g.RotateTransform(18);
                }
                using (LinearGradientBrush planet = new LinearGradientBrush(
                    new Rectangle(-28, -28, 56, 56), Color.HotPink, Color.MediumPurple, 65F))
                    g.FillEllipse(planet, -28, -28, 56, 56);
                g.FillEllipse(Brushes.MidnightBlue, -12, -7, 5, 10);
                g.FillEllipse(Brushes.MidnightBlue, 7, -7, 5, 10);
                using (Pen smile = new Pen(Color.MidnightBlue, 2))
                    g.DrawArc(smile, -6, 2, 12, 9, 10, 160);
                g.FillEllipse(Brushes.White, -43, -25, 5, 5);
                g.FillEllipse(Brushes.Pink, 39, 18, 7, 7);
            };
            Controls.Add(header);
            Label title = AddLabel(header, "ReArc Patcher", 90, 9, Color.White);
            title.Font = new Font("Segoe UI", 20F, FontStyle.Bold);
            AddLabel(header, "Give Arc a fresh orbit with a separate local profile.",
                94, 51, Color.FromArgb(221, 225, 255));

            arcInfo = AddLabel(this, "Checking for Arc...", 24, 106, Muted);
            arcInfo.Font = new Font("Segoe UI", 10F, FontStyle.Bold);

            Panel data = AddSection("Where should we start?");
            keepRadio = AddProfile(data, "Keep my existing ReArc profile", 56);
            copyRadio = AddProfile(data, "Copy my Arc Spaces, history, bookmarks and settings", 91);
            cleanRadio = AddProfile(data, "Start with a clean ReArc profile", 126);
            Label hint = AddLabel(data, "", 40, 161, Muted);
            EventHandler updateHint = delegate
            {
                bool replacing = copyRadio.Checked && existingProfile;
                hint.ForeColor = replacing ? Color.FromArgb(156, 67, 13) : Muted;
                if (replacing)
                    hint.Text = "Refreshing replaces the ReArc copy, including its saved sign-ins and browsing changes.";
                else if (keepRadio.Checked)
                    hint.Text = "Your ReArc sign-ins, Spaces and browsing history stay in place.";
                else if (cleanRadio.Checked)
                    hint.Text = "Use a separate profile without importing your Arc data.";
                else
                    hint.Text = "ReArc reads your original Arc data to create a separate copy.";
            };
            keepRadio.CheckedChanged += updateHint;
            copyRadio.CheckedChanged += updateHint;
            cleanRadio.CheckedChanged += updateHint;

            AddLabel(data, "Start page", 18, 211, Ink);
            urlBox = new TextBox();
            urlBox.Bounds = new Rectangle(116, 208, 634, 26);
            urlBox.Text = "https://www.google.com/";
            data.Controls.Add(urlBox);
            AddLabel(data, "Use an HTTP or HTTPS address. Open local files in Arc with Ctrl+O.", 113, 243, Muted);

            Panel options = AddSection("Make Arc feel at home");
            Label guard = AddLabel(options, "Always on  ·  Block shutdown sign-out, the farewell banner and automatic updates",
                18, 56, Color.FromArgb(68, 54, 170));
            guard.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            shortcutCheck = AddOption(options, "Take over my existing Arc shortcuts on the taskbar, desktop and Start Menu", 97);
            startMenuCheck = AddOption(options, "Add 'Arc (ReArc)' to the Start Menu", 134);
            backupCheck = AddOption(options, "Back up Arc's small settings files before patching", 171);
            flowCheck = AddOption(options, "Connect Flow Launcher web searches to ReArc (restarts Flow Launcher)", 208);
            AddLabel(this, "The built-in Arc app still opens stock Arc. Use an updated shortcut or 'Arc (ReArc)'.",
                24, 468, Muted);

            progressBar = new ProgressBar();
            progressBar.Bounds = new Rectangle(24, 496, 772, 6);
            Controls.Add(progressBar);
            progressLabel = AddLabel(this, "Ready.", 24, 507, Muted);
            progressLabel.AutoSize = false;
            progressLabel.AutoEllipsis = true;
            progressLabel.Size = new Size(772, 26);

            patchButton = MakeButton("Patch my Arc", new Point(626, 558), new Size(170, 38), true);
            patchButton.Click += PatchButtonClick;
            Controls.Add(patchButton);

            launchButton = MakeButton("Launch Arc now", new Point(24, 558), new Size(128, 38), false);
            launchButton.Enabled = false;
            launchButton.Click += LaunchButtonClick;
            Controls.Add(launchButton);

            undoButton = MakeButton("Undo shortcut changes", new Point(160, 558), new Size(170, 38), false);
            undoButton.Enabled = false;
            undoButton.Click += UndoButtonClick;
            Controls.Add(undoButton);

            backupButton = MakeButton("Backups...", new Point(338, 558), new Size(100, 38), false);
            backupButton.Click += delegate(object sender, EventArgs e)
            {
                using (BackupManagerForm form = new BackupManagerForm())
                {
                    form.ShowDialog(this);
                }
            };
            Controls.Add(backupButton);

            closeButton = MakeButton("Close", new Point(446, 558), new Size(78, 38), false);
            closeButton.Click += delegate(object sender, EventArgs e) { Close(); };
            Controls.Add(closeButton);

            pages = new Panel[] { data, options, AddSection("One last look") };
            summary = AddLabel(pages[2], "", 20, 58, Ink);
            summary.UseMnemonic = false;
            summary.AutoSize = false;
            summary.AutoEllipsis = true;
            summary.Size = new Size(728, 168);
            summary.Font = new Font("Segoe UI", 10.5F);
            warning = AddLabel(pages[2], "", 20, 244, Color.FromArgb(166, 23, 88));
            warning.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            string[] names = { "1   Your profile", "2   Shortcuts & extras", "3   Review" };
            for (int i = 0; i < pages.Length; i++)
            {
                Label tab = AddLabel(this, names[i], 24 + i * 260, 135, Muted);
                tab.UseMnemonic = false;
                tab.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
                tab.AutoSize = false;
                tab.Size = new Size(252, 32);
                tab.TextAlign = ContentAlignment.MiddleCenter;
                steps[i] = tab;
            }
            back = MakeButton("Back", new Point(532, 558), new Size(86, 38), false);
            next = MakeButton("Next", patchButton.Location, patchButton.Size, true);
            back.Click += delegate { ShowStep(step - 1); };
            next.Click += delegate { ShowStep(step + 1); };
            Controls.Add(back);
            Controls.Add(next);
            tips.AutoPopDelay = 12000;
            tips.SetToolTip(keepRadio, "Use this to keep your current ReArc sign-ins and browsing changes.");
            tips.SetToolTip(copyRadio, "Copies the original Arc data. Any previous copy in the Profile folder is replaced.");
            tips.SetToolTip(cleanRadio, "Uses the separate Profile-Clean folder without importing from Arc.");
            tips.SetToolTip(urlBox, "The page that opens when you launch ReArc without a link.");
            tips.SetToolTip(guard, "ReArc supplies these settings every time it launches Arc.");
            tips.SetToolTip(shortcutCheck, "Saves the original links so Undo shortcut changes can restore them.");
            tips.SetToolTip(startMenuCheck, "Adds a separate Arc (ReArc) entry to Windows Start.");
            tips.SetToolTip(backupCheck, "Saves small settings files only. This excludes your full browsing profile.");
            tips.SetToolTip(flowCheck, "Routes web searches to ReArc. You will be asked before Flow Launcher restarts.");
            tips.SetToolTip(backupButton, "Choose a backup folder, restore settings or delete snapshots.");
            tips.SetToolTip(undoButton, "Restore the saved Windows shortcuts.");
            tips.SetToolTip(launchButton, "Open the installed ReArc runtime with its saved settings.");
            tips.SetToolTip(patchButton, "Apply these choices after closing every Arc window.");
            slide.Interval = 16;
            slide.Tick += delegate
            {
                Panel page = pages[step];
                int distance = page.Left - origin;
                page.Left -= Math.Sign(distance) * Math.Max(1, Math.Abs(distance) / 4);
                if (page.Left == origin) slide.Stop();
            };
            Load += delegate
            {
                LoadStateIntoForm();
                origin = data.Left;
                ShowStep(0);
            };
            ResumeLayout(false);
            FormClosing += PatcherFormClosing;
        }

        private Button MakeButton(string text, Point location, Size size, bool primary)
        {
            Button button = new Button();
            button.Text = text;
            button.Location = location;
            button.Size = size;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(207, 195, 230);
            button.Cursor = Cursors.Hand;
            button.BackColor = primary ? Color.FromArgb(105, 45, 210) : Color.White;
            button.ForeColor = primary ? Color.White : Color.FromArgb(45, 50, 72);
            button.Font = new Font("Segoe UI", 9.5F, primary ? FontStyle.Bold : FontStyle.Regular);
            button.UseVisualStyleBackColor = false;
            return button;
        }

        private readonly Panel[] pages;
        private readonly Label[] steps = new Label[3];
        private readonly Label summary;
        private readonly Label warning;
        private readonly Button next;
        private readonly Button back;
        private readonly ToolTip tips = new ToolTip();
        private readonly System.Windows.Forms.Timer slide = new System.Windows.Forms.Timer();
        private int step;
        private int origin;

        private void ShowStep(int target)
        {
            slide.Stop();
            int direction = Math.Sign(target - step);
            step = target;
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Visible = i == step;
                steps[i].BackColor = i == step ? Color.FromArgb(105, 45, 210) : Color.FromArgb(232, 223, 249);
                steps[i].ForeColor = i == step ? Color.White : Muted;
            }
            back.Visible = step > 0;
            next.Visible = step < 2;
            next.Text = step == 0 ? "Next  →" : "Review  →";
            patchButton.Visible = step == 2;
            if (step == 2)
            {
                string profile = keepRadio.Checked ? keepRadio.Text : copyRadio.Checked ? copyRadio.Text : cleanRadio.Text;
                summary.Text = profile + "\n" +
                    "Existing shortcuts    " + (shortcutCheck.Checked ? "Update" : "Keep as they are") + "\n" +
                    "Start Menu    " + (startMenuCheck.Checked ? "Add Arc (ReArc)" : "Skip") + "\n" +
                    "Settings backup    " + (backupCheck.Checked ? "Save a snapshot" : "Skip") + "\n" +
                    "Flow Launcher    " + (flowCheck.Checked ? "Connect web searches" : "Leave as is") + "\n" +
                    "Start page    " + urlBox.Text.Trim();
                tips.SetToolTip(summary, summary.Text);
                warning.Text = existingProfile && copyRadio.Checked
                    ? "Refreshing replaces the ReArc copy and its saved sign-ins. Go back to keep it."
                    : "Close all Arc windows before you click Patch my Arc.";
            }
            if (direction != 0 && SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast)
            {
                pages[step].Left = origin + direction * 18;
                slide.Start();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                slide.Dispose();
                tips.Dispose();
            }
            base.Dispose(disposing);
        }

        private void LoadStateIntoForm()
        {
            try
            {
                arc = ArcLocator.Find();
            }
            catch
            {
                arc = null;
            }

            if (arc == null)
            {
                arcInfo.Text = "Arc for Windows was not found. Install Arc before running ReArc Patcher.";
                arcInfo.ForeColor = Color.Firebrick;
                patchButton.Enabled = false;
                copyRadio.Enabled = false;
            }
            else if (!arc.IsSupported)
            {
                arcInfo.Text = string.Format(
                    "Found Arc {0}. This patcher is validated only for Arc {1}.",
                    arc.Version, ArcLocator.SupportedVersion);
                arcInfo.ForeColor = Color.Firebrick;
                patchButton.Enabled = false;
            }
            else
            {
                arcInfo.Text = string.Format(
                    "Arc for Windows {0} detected", arc.Version);
                arcInfo.ForeColor = Color.FromArgb(24, 116, 77);
            }

            bool flowAvailable = FlowLauncherIntegration.IsAvailable;
            flowCheck.Visible = flowAvailable;
            flowCheck.Checked = flowAvailable;

            Dictionary<string, string> state = StateStore.Read();
            string currentProfile = StateStore.Get(state, "profile", "Profile");
            string profileDir;
            try
            {
                profileDir = Path.GetFullPath(Path.Combine(installDirectory, currentProfile));
            }
            catch
            {
                profileDir = "";
            }
            existingProfile = profileDir.Length > 0 &&
                              File.Exists(Path.Combine(profileDir, "StorableAuthState.json"));

            keepRadio.Visible = existingProfile;
            keepRadio.Enabled = existingProfile;
            if (existingProfile)
            {
                keepRadio.Checked = true;
                copyRadio.Text = "Refresh my ReArc copy from Arc's current data";
            }
            else
            {
                copyRadio.Text = "Copy my Arc Spaces, history, bookmarks and settings (recommended)";
                copyRadio.Checked = true;
            }

            if (arc == null || string.IsNullOrEmpty(arc.DataDirectory) || !Directory.Exists(arc.DataDirectory))
            {
                copyRadio.Enabled = false;
                if (!keepRadio.Visible) cleanRadio.Checked = true;
            }

            if (state.ContainsKey("startUrl") && !string.IsNullOrWhiteSpace(state["startUrl"]))
            {
                urlBox.Text = state["startUrl"];
            }
            if (state.ContainsKey("profile"))
            {
                string current = state["profile"];
                if (!string.Equals(current, "Profile", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(current, "Profile-Clean", StringComparison.OrdinalIgnoreCase))
                {
                    // Unknown profile names are not trusted.
                    existingProfile = false;
                    keepRadio.Visible = false;
                    copyRadio.Checked = true;
                    cleanRadio.Checked = false;
                }
            }

            launchButton.Enabled = File.Exists(Paths.RuntimePath) && File.Exists(Paths.StatePath);
            undoButton.Enabled = File.Exists(Paths.ShortcutManifestPath);
            progressBar.Value = 0;
            progressLabel.Text = "Ready.";
        }

        private void SetBusy(bool busy)
        {
            back.Enabled = !busy;
            next.Enabled = !busy;
            patchButton.Enabled = !busy && arc != null && arc.IsSupported;
            launchButton.Enabled = !busy && File.Exists(Paths.RuntimePath) && File.Exists(Paths.StatePath);
            undoButton.Enabled = !busy && File.Exists(Paths.ShortcutManifestPath);
            backupButton.Enabled = !busy;
            closeButton.Enabled = !busy;
            keepRadio.Enabled = !busy && existingProfile;
            copyRadio.Enabled = !busy && arc != null && !string.IsNullOrEmpty(arc.DataDirectory) &&
                                Directory.Exists(arc.DataDirectory);
            cleanRadio.Enabled = !busy;
            urlBox.Enabled = !busy;
            shortcutCheck.Enabled = !busy;
            startMenuCheck.Enabled = !busy;
            flowCheck.Enabled = !busy && FlowLauncherIntegration.IsAvailable;
            backupCheck.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void PatchButtonClick(object sender, EventArgs e)
        {
            if (worker != null && worker.IsBusy)
            {
                return;
            }
            if (arc == null || !arc.IsSupported)
            {
                MessageBox.Show(this, "A supported Arc installation was not found.", "ReArc Patcher",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (Process.GetProcessesByName("Arc").Length > 0)
            {
                MessageBox.Show(this, "Arc is already running. Close every Arc window, then click 'Patch my Arc' again.",
                    "ReArc Patcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string url = urlBox.Text.Trim();
            Uri parsed;
            if (!Uri.TryCreate(url, UriKind.Absolute, out parsed) ||
                (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            {
                MessageBox.Show(this, "Enter an http:// or https:// start page, for example https://www.google.com/.",
                    "ReArc Patcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ShowStep(0);
                urlBox.Focus();
                return;
            }

            PatchOptions options = new PatchOptions();
            options.Mode = keepRadio.Checked ? "keep" : (copyRadio.Checked ? "copy" : "clean");
            options.StartUrl = url;
            options.TakeShortcuts = shortcutCheck.Checked;
            options.CreateStartMenuShortcut = startMenuCheck.Checked;
            options.Backup = backupCheck.Checked;
            options.ConfigureFlowLauncher = flowCheck.Checked;
            options.ArcExe = arc.ExePath;
            options.ArcVersion = arc.Version;
            options.ArcDataDirectory = arc.DataDirectory;

            if (options.Mode == "copy" &&
                (string.IsNullOrEmpty(arc.DataDirectory) || !Directory.Exists(arc.DataDirectory)))
            {
                MessageBox.Show(this, "No old Arc data directory was found. Choose 'Start with a clean ReArc profile'.",
                    "ReArc Patcher", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            runningFlowWasStopped = false;
            runningFlowExe = "";
            if (options.ConfigureFlowLauncher)
            {
                string flowExe;
                if (FlowLauncherIntegration.IsRunning(out flowExe))
                {
                    DialogResult answer = MessageBox.Show(
                        this,
                        "Flow Launcher needs to restart once to apply ReArc as its web-search browser.\r\n\r\n" +
                        "It will be closed now and reopened after patching. Continue?",
                        "ReArc Patcher",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                    if (answer != DialogResult.Yes)
                    {
                        return;
                    }
                    runningFlowExe = FlowLauncherIntegration.StopForSettingsWrite();
                    runningFlowWasStopped = true;
                }
            }

            runningOptions = options;
            progressBar.Value = 0;
            progressLabel.Text = "Preparing...";
            SetBusy(true);

            worker = new BackgroundWorker();
            worker.WorkerReportsProgress = true;
            worker.WorkerSupportsCancellation = false;
            worker.DoWork += delegate(object s, DoWorkEventArgs args)
            {
                PatchOptions current = (PatchOptions)args.Argument;
                BackgroundWorker background = (BackgroundWorker)s;
                try
                {
                    args.Result = PatchEngine.ApplyFiles(current, delegate(int p, string m)
                    {
                        background.ReportProgress(Math.Max(0, Math.Min(100, p)), m);
                    });
                }
                catch (Exception ex)
                {
                    args.Result = ex;
                }
            };
            worker.ProgressChanged += delegate(object s, ProgressChangedEventArgs args)
            {
                progressBar.Value = Math.Max(progressBar.Minimum, Math.Min(progressBar.Maximum, args.ProgressPercentage));
                if (args.UserState != null)
                {
                    progressLabel.Text = Convert.ToString(args.UserState);
                }
            };
            worker.RunWorkerCompleted += WorkerCompleted;
            worker.RunWorkerAsync(options);
        }

        private void WorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            if (e.Error != null)
            {
                FinishWithError(e.Error);
                return;
            }
            Exception failure = e.Result as Exception;
            if (failure != null)
            {
                FinishWithError(failure);
                return;
            }

            PatchResult result = (PatchResult)e.Result;
            string summary;
            try
            {
                summary = PatchEngine.ApplyShortcuts(runningOptions, result, delegate(int p, string m)
                {
                    progressLabel.Text = m;
                    progressLabel.Refresh();
                });
                progressBar.Value = 100;
                progressLabel.Text = "ReArc is ready. Use your Arc shortcut or the new Arc (ReArc) Start Menu entry.";
            }
            catch (Exception ex)
            {
                progressLabel.Text = "Arc data is ready, but a shortcut could not be updated.";
                summary = "Arc data is ready, but a shortcut could not be updated: " + ex.Message;
            }

            if (runningOptions.ConfigureFlowLauncher)
            {
                try
                {
                    summary += " " + FlowLauncherIntegration.Apply(
                        result.InstallDirectory, result.RuntimePath, delegate(int p, string m)
                        {
                            progressLabel.Text = m;
                            progressLabel.Refresh();
                        });
                }
                catch (Exception ex)
                {
                    summary += " Flow Launcher was not configured: " + ex.Message;
                }
            }
            if (runningFlowWasStopped)
            {
                FlowLauncherIntegration.StartAgain(runningFlowExe);
                runningFlowWasStopped = false;
            }

            existingProfile = true;
            keepRadio.Visible = true;
            keepRadio.Text = "Keep my existing ReArc profile (changes from last time are kept)";
            copyRadio.Text = "Refresh my ReArc copy from Arc's current data";
            if (!keepRadio.Checked && !copyRadio.Checked && !cleanRadio.Checked)
            {
                keepRadio.Checked = true;
            }
            SetBusy(false);

            MessageBox.Show(this,
                "ReArc is ready.\r\n\r\n" + summary + "\r\n\r\nStart page: " + runningOptions.StartUrl +
                "\r\nProfile: " + result.ProfileDirectory +
                "\r\n\r\nYou can close ReArc Patcher now and launch Arc from the shortcut you normally use.",
                "ReArc Patcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void FinishWithError(Exception ex)
        {
            if (runningFlowWasStopped)
            {
                FlowLauncherIntegration.StartAgain(runningFlowExe);
                runningFlowWasStopped = false;
            }
            SetBusy(false);
            progressLabel.Text = "Patching did not complete.";
            MessageBox.Show(this, "ReArc Patcher could not finish.\r\n\r\n" + ex.Message, "ReArc Patcher",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void LaunchButtonClick(object sender, EventArgs e)
        {
            if (!File.Exists(Paths.RuntimePath))
            {
                MessageBox.Show(this, "The ReArc runtime is not installed yet. Click 'Patch my Arc' first.",
                    "ReArc Patcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            try
            {
                Process.Start(Paths.RuntimePath, "--run");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Arc could not be started.\r\n\r\n" + ex.Message, "ReArc Patcher",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void UndoButtonClick(object sender, EventArgs e)
        {
            if (Process.GetProcessesByName("Arc").Length > 0)
            {
                MessageBox.Show(this, "Arc is running. Close every Arc window before undoing.",
                    "ReArc Patcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this,
                    "Restore the original Arc shortcuts and remove the 'Arc (ReArc)' Start Menu shortcut?",
                    "Undo ReArc shortcut changes", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            try
            {
                int restored;
                int removed;
                string message = PatchEngine.UndoShortcuts(out restored, out removed);
                SetBusy(false);
                progressLabel.Text = "Arc shortcuts restored.";
                MessageBox.Show(this, message + "\r\n\r\nThe copied ReArc profile was kept for safety.",
                    "ReArc Patcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "The shortcut changes could not be undone.\r\n\r\n" + ex.Message,
                    "ReArc Patcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void PatcherFormClosing(object sender, FormClosingEventArgs e)
        {
            if (worker != null && worker.IsBusy)
            {
                e.Cancel = true;
                MessageBox.Show(this, "Wait for the current patch operation to finish before closing.",
                    "ReArc Patcher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // Arc's browser profile contains cache paths longer than the legacy
            // MAX_PATH limit. Opt this process into the .NET long-path code path.
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);

            if (args.Length > 0 && string.Equals(args[0], "--run", StringComparison.OrdinalIgnoreCase))
            {
                return RuntimeLauncher.Run(args);
            }
            if (RuntimeLauncher.HasHttpUrl(args))
            {
                // Flow Launcher starts the configured custom browser as:
                //     "ReArc Runtime.exe" "https://www.google.com/search?q=..."
                return RuntimeLauncher.Run(args);
            }
            if (args.Length > 0 && string.Equals(args[0], "--apply", StringComparison.OrdinalIgnoreCase))
            {
                return CommandLine.Apply(args);
            }
            if (args.Length > 0 && string.Equals(args[0], "--undo", StringComparison.OrdinalIgnoreCase))
            {
                return CommandLine.Undo(args);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new PatcherForm());
            return 0;
        }
    }
}
