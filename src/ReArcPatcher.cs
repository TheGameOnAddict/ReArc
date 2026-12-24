// ReArc Patcher - Copyright (C) 2026 TheGameOnAddict
// SPDX-License-Identifier: GPL-3.0-only
// Distributed without warranty. See LICENSE for the full terms.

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
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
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
        public bool UseReArcIcon = true; public bool RemindOnLaunch;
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
        public readonly List<string> UpdatedPins = new List<string>();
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

        public static bool UseReArcIcon(Dictionary<string, string> state)
        {
            return !string.Equals(Get(state, "useReArcIcon", "true"), "false", StringComparison.OrdinalIgnoreCase);
        }

        public static void Write(string profileName, string startUrl, string arcExe, string arcVersion, bool useReArcIcon, bool remindOnLaunch)
        {
            Directory.CreateDirectory(Paths.InstallDirectory);
            File.WriteAllLines(Paths.StatePath, new string[]
            {
                "# ReArc runtime state. Written by ReArc Patcher.",
                "profile=" + profileName,
                "startUrl=" + startUrl,
                "arcExe=" + arcExe,
                "arcVersion=" + arcVersion,
                "remindOnLaunch=" + (remindOnLaunch ? "true" : "false"),
                "useReArcIcon=" + (useReArcIcon ? "true" : "false")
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
            if (options.UseReArcIcon) TaskbarIdentity.InstallIcon();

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
            StateStore.Write(profileName, options.StartUrl, arc.ExePath, arc.Version, options.UseReArcIcon, options.RemindOnLaunch);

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

            // A new taskbar pin can be a renamed copy of a Start menu link.
            // Discover these by target, without replacing the original Undo records.
            Dictionary<string, ShortcutEntry> manifest = LoadShortcutManifest();
            List<ArcShortcutInfo> shortcuts = new List<ArcShortcutInfo>();
            int already = 0;
            report(0, "Looking for existing Arc shortcuts...");
            foreach (ArcShortcutInfo link in FindArcShortcuts())
            {
                if (!SamePath(link.TargetPath, result.RuntimePath))
                {
                    if (options.TakeShortcuts) shortcuts.Add(link);
                    continue;
                }

                try
                {
                    string arguments = link.Arguments;
                    ShortcutEntry entry;
                    if (arguments == "--run" && manifest.TryGetValue(link.Path, out entry) &&
                        !entry.IsNew && File.Exists(entry.BackupPath))
                    {
                        string originalTarget, originalArgs;
                        ReadShortcut(entry.BackupPath, out originalTarget, out originalArgs);
                        arguments = RuntimeArguments(originalArgs);
                    }
                    RetargetShortcut(link.Path, arguments, options);
                    if (SamePath(Path.GetDirectoryName(link.Path), TaskbarFolder)) result.UpdatedPins.Add(link.Path);
                    already++;
                }
                catch (Exception ex)
                {
                    failures.Add(Path.GetFileName(link.Path) + ": " + ex.Message);
                }
            }

            if (options.TakeShortcuts)
            {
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
                            RetargetShortcut(shortcut.Path, RuntimeArguments(shortcut.Arguments), options);
                            if (SamePath(Path.GetDirectoryName(shortcut.Path), TaskbarFolder)) result.UpdatedPins.Add(shortcut.Path);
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
                    if (!File.Exists(newShortcut))
                    {
                        RetargetShortcut(newShortcut, "--run", options);
                        RecordShortcut(newShortcut, null, true);
                    }
                    else
                    {
                        string target, arguments;
                        ReadShortcut(newShortcut, out target, out arguments);
                        if (!SamePath(target, result.RuntimePath))
                            throw new IOException("A different shortcut already exists at " + newShortcut);
                    }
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
                summary.Append("No additional Arc shortcuts were redirected.");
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

        private static readonly string TaskbarFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

        public static async Task RefreshPins(PatchResult result)
        {
            if (result.UpdatedPins.Count == 0) return;
            // Explorer can still have the previous group's icon cached during the
            // initial update. Re-read the final link after the shell has settled.
            await Task.Delay(1500);
            foreach (string path in result.UpdatedPins)
            {
                if (!File.Exists(path)) continue;
                try
                {
                    dynamic shell = NewShell();
                    dynamic link = shell.CreateShortcut(path);
                    if (SamePath((string)link.TargetPath, result.RuntimePath))
                        TaskbarIdentity.NotifyLinkChanged(path, (string)link.IconLocation);
                }
                catch (COMException ex) { Debug.WriteLine(ex.Message); }
            }
        }

        private static List<string> ShortcutRoots()
        {
            List<string> roots = new List<string>();
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            roots.Add(TaskbarFolder);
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
                        bool managed = SamePath(target, Paths.RuntimePath) &&
                            Regex.IsMatch(args ?? "", @"^--run(?:\s|$)", RegexOptions.IgnoreCase);
                        if (managed || IsArcShortcut(file, target, args))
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

        private static string RuntimeArguments(string original)
        {
            Match match = Regex.Match(original ?? "",
                @"(?:^|\s)""?--(?:remote-debugging-port|debug-port)=(\d{1,5})""?(?=\s|$)", RegexOptions.IgnoreCase);
            int port;
            if (match.Success && int.TryParse(match.Groups[1].Value, out port) && port > 0 && port <= 65535)
                return "--run --debug-port=" + port.ToString(CultureInfo.InvariantCulture);
            return "--run";
        }

        private static void RetargetShortcut(string path, string arguments, PatchOptions options)
        {
            // PropertyStore.Commit can rename the old file to ~RF*.TMP. Explorer tracks
            // that rename for live pins. Do all shell saves outside the watched folder.
            string staged = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".lnk");
            try
            {
                if (File.Exists(path)) File.Copy(path, staged);
                dynamic shell = NewShell();
                dynamic shortcut = shell.CreateShortcut(staged);
                shortcut.TargetPath = Paths.RuntimePath;
                shortcut.Arguments = arguments;
                shortcut.WorkingDirectory = Paths.InstallDirectory;
                shortcut.IconLocation = TaskbarIdentity.IconLocation(options);
                shortcut.Description = "Launch Arc with ReArc";
                shortcut.WindowStyle = 1;
                shortcut.Save();
                TaskbarIdentity.UpdateShortcut(staged, options.UseReArcIcon);
                WriteLinkInPlace(path, File.ReadAllBytes(staged));
                TaskbarIdentity.NotifyLinkChanged(path, TaskbarIdentity.IconLocation(options));
            }
            finally { File.Delete(staged); }
        }

        private static void WriteLinkInPlace(string path, byte[] bytes)
        {
            if (!File.Exists(path))
            {
                using (FileStream file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                    file.Write(bytes, 0, bytes.Length);
            }
            else
            {
                using (FileStream file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    byte[] original = new byte[file.Length];
                    int read = 0;
                    while (read < original.Length)
                    {
                        int count = file.Read(original, read, original.Length - read);
                        if (count == 0) throw new EndOfStreamException();
                        read += count;
                    }
                    if (original.SequenceEqual(bytes)) return;
                    try
                    {
                        file.Position = 0;
                        file.Write(bytes, 0, bytes.Length);
                        file.SetLength(bytes.Length);
                        file.Flush(true);
                    }
                    catch
                    {
                        file.Position = 0;
                        file.Write(original, 0, original.Length);
                        file.SetLength(original.Length);
                        throw;
                    }
                }
            }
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

    internal static class TaskbarIdentity
    {
        private const string AppId = "TheGameOnAddict.ReArc.Browser";
        private static readonly Guid AppModel = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
        private const uint RelaunchCommand = 2, RelaunchIcon = 3, RelaunchName = 4, ApplicationId = 5;

        [StructLayout(LayoutKind.Sequential, Pack = 4)]
        private struct PropertyKey
        {
            public Guid Format;
            public uint Id;
        }

        // The project targets x64. Only VT_EMPTY and VT_LPWSTR are written.
        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PropertyValue
        {
            [FieldOffset(0)] public ushort Type;
            [FieldOffset(8)] public IntPtr Text;
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            void GetCount(out uint count);
            void GetAt(uint index, out PropertyKey key);
            void GetValue(ref PropertyKey key, out PropertyValue value);
            void SetValue(ref PropertyKey key, ref PropertyValue value);
            void Commit();
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        private static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr context,
            uint flags, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

        [DllImport("shell32.dll", PreserveSig = false)]
        private static extern void SHGetPropertyStoreForWindow(IntPtr window, ref Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

        private static void Set(IPropertyStore store, uint id, string text)
        {
            PropertyKey key = new PropertyKey { Format = AppModel, Id = id };
            PropertyValue value = new PropertyValue();
            if (text != null)
            {
                value.Type = (ushort)VarEnum.VT_LPWSTR;
                value.Text = Marshal.StringToCoTaskMemUni(text);
            }
            try { store.SetValue(ref key, ref value); }
            finally { Marshal.FreeCoTaskMem(value.Text); }
        }

        // Arc 1.137.1.2 uses its package identity when the window has no override.
        private const string ArcAppId = "TheBrowserCompany.Arc_ttt1ap7aakyb4!Arc";

        // Explorer caches icons by resource path. Give each artwork revision its
        // own path, shared by the pin, the Start menu and the window relaunch data.
        private static readonly string IconPath = Path.Combine(Paths.InstallDirectory, "ReArc-Orbit-v4.ico");

        public static void InstallIcon()
        {
            using (Stream resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("ReArc.ico"))
            using (MemoryStream buffer = new MemoryStream())
            {
                resource.CopyTo(buffer);
                byte[] bytes = buffer.ToArray();
                if (File.Exists(IconPath) && File.ReadAllBytes(IconPath).SequenceEqual(bytes)) return;
                string temp = IconPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, bytes);
                    if (File.Exists(IconPath)) File.Replace(temp, IconPath, null);
                    else File.Move(temp, IconPath);
                }
                finally { File.Delete(temp); }
            }
        }

        private static string ReArcIcon
        {
            get { return (File.Exists(IconPath) ? IconPath : Paths.RuntimePath) + ",0"; }
        }

        public static string IconLocation(PatchOptions options)
        {
            if (options.UseReArcIcon) return ReArcIcon;
            string folder = Path.GetDirectoryName(options.ArcExe);
            string icon = Path.Combine(folder, "ARC_SoftwareUpdaterClient.bundle", "TaskSwitcher_Arc.ico");
            if (!File.Exists(icon)) icon = Path.Combine(folder, "assets", "DesktopShortcut.ico");
            return (File.Exists(icon) ? icon : options.ArcExe) + ",0";
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern void SHChangeNotify(int change, uint flags, string path, IntPtr unused);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShellFileInfo
        {
            public IntPtr Icon;
            public int IconIndex;
            public uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SHGetFileInfo(string path, uint attributes, out ShellFileInfo info, uint size, uint flags);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern void SHUpdateImage(string path, int index, uint flags, int imageIndex);

        public static void NotifyLinkChanged(string path, string iconLocation)
        {
            const int updateItem = 0x2000;
            const uint pathW = 5, flush = 0x1000;
            const uint systemIconIndex = 0x4000;
            SHChangeNotify(updateItem, pathW | flush, path, IntPtr.Zero);
            int separator = string.IsNullOrEmpty(iconLocation) ? -1 : iconLocation.LastIndexOf(',');
            if (separator <= 0) return;
            string iconFile = iconLocation.Substring(0, separator);
            ShellFileInfo info;
            // Refresh only this resource's image slot, never the old Arc icon's slot.
            if (SHGetFileInfo(iconFile, 0, out info, (uint)Marshal.SizeOf(typeof(ShellFileInfo)), systemIconIndex) != IntPtr.Zero)
                SHUpdateImage(iconFile, 0, 0, info.IconIndex);
            SHChangeNotify(updateItem, pathW | flush, path, IntPtr.Zero);
        }

        public static void UpdateShortcut(string path, bool enabled)
        {
            Guid iid = typeof(IPropertyStore).GUID;
            IPropertyStore store;
            const uint readWrite = 2;
            SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, readWrite, ref iid, out store);
            try
            {
                Set(store, ApplicationId, enabled ? AppId : ArcAppId);
                store.Commit();
            }
            finally { Marshal.ReleaseComObject(store); }
        }

        private static void SetWindowIdentity(IntPtr window, int debugPort)
        {
            Guid iid = typeof(IPropertyStore).GUID;
            IPropertyStore store;
            SHGetPropertyStoreForWindow(window, ref iid, out store);
            try
            {
                // Windows evaluates relaunch properties when the group ID changes.
                string command = "\"" + Paths.RuntimePath + "\" --run";
                if (debugPort > 0) command += " --debug-port=" + debugPort.ToString(CultureInfo.InvariantCulture);
                Set(store, RelaunchCommand, command);
                Set(store, RelaunchName, "ReArc");
                Set(store, RelaunchIcon, ReArcIcon);
                Set(store, ApplicationId, AppId);
            }
            finally { Marshal.ReleaseComObject(store); }
        }

        private delegate bool WindowCallback(IntPtr window, IntPtr data);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowCallback callback, IntPtr data);
        [DllImport("user32.dll", EntryPoint = "GetWindowThreadProcessId")]
        private static extern uint WindowOwner(IntPtr window, out uint processId);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr kind,
            IntPtr icon, uint flags, uint timeout, out IntPtr result);

        public static void Follow(Process browser, int debugPort)
        {
            // A URL forwarded to an existing browser usually exits immediately.
            // Never search by name or change windows belonging to other Arc sessions.
            if (browser == null || browser.WaitForExit(150)) return;
            uint pid = (uint)browser.Id;
            HashSet<IntPtr> known = new HashSet<IntPtr>();
            using (Icon icon = Icon.ExtractAssociatedIcon(Paths.RuntimePath))
            {
                if (icon == null) return;
                do
                {
                    HashSet<IntPtr> visible = new HashSet<IntPtr>();
                    EnumWindows(delegate(IntPtr window, IntPtr unused)
                    {
                        uint owner;
                        WindowOwner(window, out owner);
                        const uint getOwner = 4;
                        if (owner == pid && IsWindowVisible(window) && GetWindow(window, getOwner) == IntPtr.Zero)
                            visible.Add(window);
                        return true;
                    }, IntPtr.Zero);

                    known.IntersectWith(visible);
                    foreach (IntPtr window in visible)
                    {
                        uint owner;
                        WindowOwner(window, out owner);
                        if (owner != pid || browser.HasExited || !known.Add(window)) continue;
                        try { SetWindowIdentity(window, debugPort); }
                        catch (COMException) { /* Some packaged windows reject shell properties. */ }
                        const uint setIcon = 0x80, abortIfHung = 2;
                        IntPtr ignored;
                        SendMessageTimeout(window, setIcon, new IntPtr(1), icon.Handle, abortIfHung, 200, out ignored);
                    }
                } while (!browser.WaitForExit(known.Count == 0 ? 400 : 1500));
            }
        }
    }

    internal sealed class EngineInfo
    {
        public Version Chromium;
        public DateTime? FileDate;

        public static EngineInfo Read(ArcInstall arc)
        {
            EngineInfo info = new EngineInfo();
            if (arc == null || !arc.IsSupported) return info;
            try
            {
                string path = Path.Combine(arc.PackageDirectory ?? Path.GetDirectoryName(arc.ExePath), "ArcCore.dll");
                string version = FileVersionInfo.GetVersionInfo(path).ProductVersion;
                Version parsed;
                if (Version.TryParse(version, out parsed) && parsed.Revision >= 0) info.Chromium = parsed;
                DateTime date = File.GetLastWriteTimeUtc(path).Date;
                if (date.Year >= 2023 && date <= DateTime.UtcNow.Date) info.FileDate = date;
            }
            catch (Exception ex) { Debug.WriteLine(ex.Message); }
            return info;
        }

        public string EngineText
        {
            get { return "Chromium   " + (Chromium == null ? "version unavailable" : Chromium.ToString()); }
        }

        public string AgeText
        {
            get
            {
                if (!FileDate.HasValue) return "Engine file age unavailable";
                int days = (DateTime.UtcNow.Date - FileDate.Value).Days;
                return "Engine file dated " + FileDate.Value.ToString("MMM d, yyyy", CultureInfo.InvariantCulture)
                    + "   ·   " + days + (days == 1 ? " day" : " days") + " ago";
            }
        }

        // Windows Chrome Stable is an upstream comparison, not an Arc patch inventory.
        public static Version LatestStable()
        {
            const string endpoint = "https://versionhistory.googleapis.com/v1/chrome/platforms/win64/channels/stable/versions?order_by=version%20desc&pageSize=1";
            System.Net.HttpWebRequest request = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(endpoint);
            request.Timeout = request.ReadWriteTimeout = 8000;
            request.AllowAutoRedirect = false;
            using (System.Net.WebResponse response = request.GetResponse())
            using (StreamReader reader = new StreamReader(response.GetResponseStream()))
            {
                char[] chars = new char[16385];
                int n = reader.ReadBlock(chars, 0, chars.Length);
                if (n == chars.Length) throw new InvalidDataException();
                return ParseStable(new string(chars, 0, n));
            }
        }

        internal static Version ParseStable(string json)
        {
            Dictionary<string, object> result = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            System.Collections.IList rows = (System.Collections.IList)result["versions"];
            string number = (string)((Dictionary<string, object>)rows[0])["version"];
            Version value;
            if (!Version.TryParse(number, out value) || value.Revision < 0) throw new InvalidDataException();
            return value;
        }
    }

    internal sealed class LaunchReminder : Form
    {
        public LaunchReminder(EngineInfo info)
        {
            Text = "ReArc";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = MinimizeBox = false;
            Font = new Font("Segoe UI", 10F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(514, 282);
            BackColor = Color.FromArgb(23,22,32);
            ForeColor = Color.White;
            PatcherForm.AddLabel(this, "REARC    /    SECURITY REMINDER", 24, 20, Color.Plum).Font =
                new Font("Segoe UI", 9F, FontStyle.Bold);
            PatcherForm.AddLabel(this, "Arc no longer gets security fixes", 21, 48, Color.White).Font =
                new Font("Segoe UI", 19F, FontStyle.Bold);
            PatcherForm.AddLabel(this, info.EngineText + "\n" + info.AgeText, 24, 94, Color.FromArgb(196,187,239));
            PatcherForm.AddLabel(this, "ReArc cannot update Chromium. Even opening a page can\nput your data at risk. Use a maintained browser for the web.", 24, 156, Color.White);
            Button cancel = PatcherForm.MakeButton("Cancel", new Point(24, 217), new Size(114,44), true);
            Button open = PatcherForm.MakeButton("Open Arc anyway", new Point(310,217), new Size(180,44), false);
            cancel.DialogResult = DialogResult.Cancel;
            open.DialogResult = DialogResult.OK;
            Controls.Add(cancel);
            Controls.Add(open);
            CancelButton = cancel;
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

                if (!HasHttpUrl(args) && StateStore.Get(state, "remindOnLaunch", "false") == "true")
                {
                    Application.EnableVisualStyles();
                    using (LaunchReminder warning = new LaunchReminder(EngineInfo.Read(arc)))
                        if (warning.ShowDialog() != DialogResult.OK) return 0;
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
                using (Process browser = Process.Start(psi))
                {
                    if (StateStore.UseReArcIcon(state))
                    {
                        try { TaskbarIdentity.Follow(browser, debugPort); }
                        catch (Exception ex) { Debug.WriteLine(ex.Message); }
                    }
                }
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
                    UseReArcIcon = StateStore.UseReArcIcon(StateStore.Read()),
                    RemindOnLaunch = StateStore.Get(StateStore.Read(), "remindOnLaunch", "false") == "true",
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
                PatchEngine.RefreshPins(result).GetAwaiter().GetResult();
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
            BackColor = Color.FromArgb(23, 22, 32);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9F);

            Label title = new Label();
            title.Text = "Backups and recovery";
            title.Font = new Font("Segoe UI", 17F, FontStyle.Bold);
            title.ForeColor = Color.White;
            title.AutoSize = true;
            title.Location = new Point(22, 16);
            Controls.Add(title);

            Label intro = new Label();
            intro.Text = "Review snapshot sizes, restore settings or delete old snapshots to free space. Your ReArc profile is stored separately.";
            intro.ForeColor = Color.FromArgb(193, 189, 210);
            intro.AutoSize = true;
            intro.Location = new Point(24, 52);
            Controls.Add(intro);

            Label pathLabel = new Label();
            pathLabel.Text = "Backup location:";
            pathLabel.AutoSize = true;
            pathLabel.Location = new Point(24, 88);
            Controls.Add(pathLabel);

            pathBox = new TextBox();
            pathBox.BackColor = Color.FromArgb(35, 34, 46);
            pathBox.ForeColor = Color.White;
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
            summaryLabel.ForeColor = Color.FromArgb(193, 189, 210);
            summaryLabel.Location = new Point(24, 164);
            Controls.Add(summaryLabel);

            backupList = new ListView();
            backupList.BackColor = Color.FromArgb(35, 34, 46);
            backupList.ForeColor = Color.White;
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
            note.Text = "Use Restore selected for Arc or Flow Launcher settings. For shortcuts, choose Tools → Undo shortcut changes.\r\n" +
                        "Deleting a 'Shortcuts-' backup can make that Undo unavailable. Changing the location affects future backups only.";
            note.ForeColor = Color.FromArgb(255, 209, 153);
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

        internal static Button MakeButton(string text, Point location, Size size, bool primary)
        {
            Button button = new RoundedButton();
            button.Text = text;
            button.Location = location;
            button.Size = size;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(66, 61, 84);
            button.Cursor = Cursors.Hand;
            button.BackColor = primary ? Color.FromArgb(119, 72, 232) : Color.FromArgb(39, 37, 52);
            button.ForeColor = Color.White;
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

    internal static class RoundedUI
    {
        public static GraphicsPath Shape(RectangleF bounds, float radius)
        {
            float d = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void Surface(Control control, Graphics g, Color fill, Color border, float radius)
        {
            float scale = g.DpiX / 96F;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(control.Parent.BackColor);
            RectangleF bounds = new RectangleF(scale, scale, control.Width - 2 * scale, control.Height - 2 * scale);
            using (GraphicsPath path = Shape(bounds, radius * scale))
            using (Brush brush = new SolidBrush(fill))
            using (Pen pen = new Pen(border, scale))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
        }

        public static void DrawSwitch(ButtonBase row, Graphics g, bool selected)
        {
            float scale = g.DpiX / 96F;
            float height = 22 * scale;
            float width = 40 * scale;
            float left = row.Width - width - 4 * scale;
            float top = (row.Height - height) / 2;
            Color fill = selected ? Color.FromArgb(47, 38, 72) : Color.FromArgb(35, 34, 46);
            Color edge = selected ? Color.FromArgb(121, 90, 190) : Color.FromArgb(49, 48, 62);
            Surface(row, g, fill, edge, 16);
            left -= 16 * scale;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color track = selected ? Color.FromArgb(145, 95, 255) : Color.FromArgb(85, 84, 103);
            if (!row.Enabled) track = ControlPaint.Light(track);
            using (GraphicsPath path = Shape(new RectangleF(left, top, width, height), height / 2))
            using (Brush brush = new SolidBrush(track))
                g.FillPath(brush, path);
            float inset = 2 * scale;
            float x = selected ? left + width - height : left;
            g.FillEllipse(Brushes.White, x + inset, top + inset, height - 2 * inset, height - 2 * inset);
            int insetX = (int)(18 * scale);
            int textLeft = insetX;
            if (row.Image != null)
            {
                int size = (int)(32 * scale);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(row.Image, insetX, (row.Height - size) / 2, size, size);
                textLeft += size + (int)(14 * scale);
            }
            Rectangle label = new Rectangle(textLeft, (int)(10 * scale), (int)left - textLeft - insetX, row.Height / 3);
            TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            using (Font title = new Font("Segoe UI", 11F, FontStyle.Bold))
                TextRenderer.DrawText(g, row.Text, title, label, row.Enabled ? row.ForeColor : SystemColors.GrayText, flags);
            label.Y += (int)(24 * scale);
            TextRenderer.DrawText(g, row.AccessibleDescription, row.Font, label, Color.FromArgb(193, 189, 210), flags);
        }
    }

    internal sealed class ProfileSwitch : RadioButton
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            RoundedUI.DrawSwitch(this, e.Graphics, Checked);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -12, -7));
        }
    }

    internal sealed class OptionSwitch : CheckBox
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            RoundedUI.DrawSwitch(this, e.Graphics, Checked);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -12, -7));
        }
    }

    internal sealed class RoundedButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            bool hover = Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position));
            Color fill = BackColor;
            if (!Enabled) fill = Color.FromArgb(53, 51, 68);
            else if (hover) fill = BackColor == Color.White ? Color.FromArgb(237, 229, 255) : ControlPaint.Dark(BackColor, 0.1F);
            Color edge = Focused ? Color.MediumPurple : FlatAppearance.BorderColor;
            RoundedUI.Surface(this, e.Graphics, fill, edge, 13);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : SystemColors.GrayText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -9, -6));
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
        private CheckBox iconCheck;
        private CheckBox backupCheck;
        private ProgressBar progressBar;
        private Label progressLabel;
        private Button patchButton;
        private Button launchButton;
        private readonly ContextMenuStrip toolsMenu = new ContextMenuStrip();
        private readonly ToolStripMenuItem undoButton = new ToolStripMenuItem("Undo shortcut changes");
        private readonly ToolStripMenuItem backupButton = new ToolStripMenuItem("Backups and recovery");
        private readonly Label profileHint;
        private readonly Panel startPage;
        private readonly Panel sidebar;
        private readonly Label backupPath;
        private readonly string[] stepNames = { "Security", "Profile", "Shortcuts", "Backups", "Review" };

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1;
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        }
        private Button closeButton;

        private static readonly Color Ink = Color.FromArgb(245, 243, 253);
        private static readonly Color Muted = Color.FromArgb(182, 179, 201);

        internal static Label AddLabel(Control parent, string text, int x, int y, Color color)
        {
            Label label = new Label();
            label.Text = text;
            label.UseMnemonic = false;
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
            panel.Bounds = new Rectangle(278, 62, 606, 426);
            panel.BackColor = BackColor;
            Controls.Add(panel);
            Label heading = AddLabel(panel, title, 0, 0, Ink);
            heading.Font = new Font("Segoe UI", 22F, FontStyle.Bold);
            return panel;
        }

        private static CheckBox AddOption(Panel panel, string text, string detail, int top)
        {
            CheckBox option = new OptionSwitch();
            option.Cursor = Cursors.Hand;
            option.Bounds = new Rectangle(0, top, 606, 70);
            option.Text = text;
            option.AccessibleDescription = detail;
            option.Checked = true;
            panel.Controls.Add(option);
            return option;
        }

        private static RadioButton AddProfile(Panel panel, string text, string detail, int top)
        {
            RadioButton choice = new ProfileSwitch();
            choice.Cursor = Cursors.Hand;
            choice.Bounds = new Rectangle(0, top, 606, 70);
            choice.Text = text;
            choice.AccessibleDescription = detail;
            panel.Controls.Add(choice);
            return choice;
        }

        private static readonly Color Alert = Color.FromArgb(255, 181, 157);
        private readonly Label engineName, engineDate, checkStatus;
        private readonly Button checkStable;
        private readonly CheckBox reminder, acknowledge;
        private EngineInfo engine;

        private void SetEngine(EngineInfo info)
        {
            engine = info;
            engineName.Text = info.EngineText;
            engineDate.Text = info.AgeText;
            checkStable.Enabled = info.Chromium != null;
            if (!checkStable.Enabled)
                checkStatus.Text = "We couldn’t verify this Arc installation’s engine version.\nTreat it as unsupported even when the version is unavailable.";
        }

        private void ShowComparison(Version stable)
        {
            checkStable.Enabled = true;
            checkStatus.ForeColor = Alert;
            if (stable == null)
            {
                checkStatus.Text = "Couldn’t reach Google or read its response. Try again later.\nArc remains unsupported.";
                return;
            }
            if (stable > engine.Chromium)
                checkStatus.Text = "Newer Windows Chrome Stable release available   ·   " + stable +
                    "\nArc may be missing security fixes. This check cannot install them.";
            else
            {
                checkStatus.ForeColor = Muted;
                checkStatus.Text = "Windows Chrome Stable   ·   " + stable + "   ·   No newer version found\nArc remains unsupported. Version numbers cannot confirm safety.";
            }
        }

        private async void CheckVersions(object sender, EventArgs e)
        {
            checkStable.Enabled = false;
            checkStatus.ForeColor = Muted;
            checkStatus.Text = "Checking Google’s Windows Chrome Stable release…\nYou can continue setup while this runs.";
            Version stable = null;
            try { stable = await Task.Run(new Func<Version>(EngineInfo.LatestStable)); }
            catch (Exception ex) { Debug.WriteLine(ex.Message); }
            if (!IsDisposed && !Disposing) ShowComparison(stable);
        }

        public PatcherForm()
        {
            SuspendLayout();
            Text = "ReArc Patcher";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(23, 22, 32);
            ForeColor = Ink;
            Font = new Font("Segoe UI", 10F);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScroll = true;
            ClientSize = new Size(922, 582);

            Panel header = new Panel();
            sidebar = header;
            header.Bounds = new Rectangle(0, 0, 240, 582);
            header.BackColor = Color.FromArgb(17, 14, 29);
            Stream iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ReArcTile.png");
            Image headerIcon = Image.FromStream(iconStream);
            header.Disposed += delegate
            {
                headerIcon.Dispose();
                iconStream.Dispose();
            };
            header.Paint += delegate(object sender, PaintEventArgs pe)
            {
                Graphics g = pe.Graphics;
                g.ScaleTransform(header.Width / 240F, header.Height / 582F);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(headerIcon, new Rectangle(19, 21, 58, 58));
                DrawSteps(g);
                DrawOrbit(g);
            };
            Controls.Add(header);
            AddLabel(header, "ReArc", 80, 31, Color.White).Font = new Font("Segoe UI", 18F, FontStyle.Bold);
            arcInfo = AddLabel(this, "Looking for Arc…", 282, 28, Color.FromArgb(151, 227, 201));
            arcInfo.Font = new Font("Segoe UI", 9.5F);

            Panel safety = AddSection("Arc no longer gets security fixes");
            AddLabel(safety, "Updating ReArc does not update Arc or its Chromium engine.", 3, 49, Alert).Font =
                new Font("Segoe UI", 11F, FontStyle.Bold);
            AddLabel(safety, "Even opening a web page can expose your data. Use a maintained browser\nfor everyday browsing, sign-ins and payments.", 3, 80, Muted);
            engineName = AddLabel(safety, "", 3, 136, Ink);
            engineName.Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            engineDate = AddLabel(safety, "", 3, 164, Muted);
            tips.SetToolTip(engineDate, "ArcCore.dll modification date in UTC. This is not a security patch date.");
            checkStable = MakeButton("Check versions", new Point(438, 139), new Size(166,42), false);
            safety.Controls.Add(checkStable);
            tips.SetToolTip(checkStable, "Ask Google for Chrome Stable on Windows. No Arc version or profile data is sent.");
            checkStable.Click += CheckVersions;
            checkStatus = AddLabel(safety, "", 3, 200, Muted);
            checkStatus.Text = "Optional check via Google’s Chrome version history.\nThis compares version numbers only. It cannot verify Arc’s security.";
            reminder = AddOption(safety, "Remind me when I open Arc", "Show a warning on shortcut launches. Searches and links skip it.", 270);
            reminder.Checked = false;
            acknowledge = AddOption(safety, "I understand the risk", "Required to continue. ReArc cannot protect me from browser flaws.", 348);
            acknowledge.Checked = false;
            tips.SetToolTip(reminder, "Change this preference by running setup again. Flow Launcher searches are never interrupted.");
            acknowledge.CheckedChanged += delegate { if (step == 0) next.Enabled = acknowledge.Checked; };

            Panel data = AddSection("Choose your profile");
            profileHint = AddLabel(data, "", 4, 46, Muted);
            keepRadio = AddProfile(data, "Keep my ReArc profile", "Continue with your current sign-ins, Spaces and history.", 78);
            copyRadio = AddProfile(data, "Import from Arc", "Copy your Spaces, history, bookmarks and settings.", 156);
            cleanRadio = AddProfile(data, "Start fresh", "Use a separate profile without importing from Arc.", 234);

            startPage = new Panel();
            startPage.Bounds = new Rectangle(0, 323, 606, 90);
            data.Controls.Add(startPage);
            AddLabel(startPage, "Start page", 3, 0, Ink).Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            urlBox = new TextBox();
            Panel field = new Panel();
            field.Bounds = new Rectangle(0, 30, 606, 46);
            field.BackColor = Color.FromArgb(35, 34, 46);
            field.Paint += delegate(object sender, PaintEventArgs e)
            {
                Color edge = urlBox.Focused ? Color.MediumPurple : Color.FromArgb(64, 60, 82);
                RoundedUI.Surface(field, e.Graphics, field.BackColor, edge, 13);
            };
            startPage.Controls.Add(field);
            urlBox.BorderStyle = BorderStyle.None;
            urlBox.BackColor = field.BackColor;
            urlBox.ForeColor = Ink;
            urlBox.Bounds = new Rectangle(15, 13, 572, 20);
            urlBox.GotFocus += delegate { field.Invalidate(); };
            urlBox.LostFocus += delegate { field.Invalidate(); };
            urlBox.Text = "https://www.google.com/";
            field.Controls.Add(urlBox);


            Panel options = AddSection("How do you open Arc?");
            AddLabel(options, "Choose which links should open your ReArc profile.", 4, 48, Muted);
            shortcutCheck = AddOption(options, "Use my existing shortcuts", "Update Arc links on the taskbar, desktop and Start menu.", 86);
            startMenuCheck = AddOption(options, "Add Arc (ReArc) to Start", "The built-in Arc entry will still open the original browser.", 164);
            iconCheck = AddOption(options, "Use the ReArc icon", "", 242);
            iconCheck.CheckedChanged += delegate { UpdateIconPreview(); };
            flowCheck = AddOption(options, "Connect Flow Launcher", "Send web searches to ReArc. Flow will restart if it’s open.", 320);
            AddLabel(options, "ReArc blocks shutdown sign-out, the farewell banner and automatic updates.", 4, 397, Muted);

            Panel backups = AddSection("Backups & recovery");
            AddLabel(backups, "Each snapshot lets you restore settings from before a change.", 4, 46, Muted);
            backupCheck = AddOption(backups, "Back up Arc settings", "Save a dated copy of Arc’s small settings files before patching.", 78);
            AddLabel(backups, "Your browsing profile is separate. Refreshing it can replace saved sign-ins.\n" +
                "ReArc also saves shortcuts and Flow Launcher settings when it changes them.", 4, 160, Muted);
            AddLabel(backups, "Save location", 4, 218, Ink).Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            backupPath = AddLabel(backups, "", 4, 247, Muted);
            backupPath.AutoSize = false;
            backupPath.AutoEllipsis = true;
            backupPath.UseMnemonic = false;
            backupPath.Size = new Size(423, 28);
            Button manage = MakeButton("Manage backups", new Point(438, 224), new Size(166, 44), false);
            manage.Click += delegate { backupButton.PerformClick(); };
            backups.Controls.Add(manage);
            AddLabel(backups, "Free up space later", 4, 299, Ink).Font = new Font("Segoe UI", 11F, FontStyle.Bold);
            AddLabel(backups, "Reopen ReArc Patcher and choose Tools → Backups and recovery.\n" +
                "Check the sizes, select old snapshots and choose Delete selected.\n" +
                "Keep shortcut backups if you want to undo those changes.", 4, 329, Muted);

            progressBar = new ProgressBar();
            progressBar.Bounds = new Rectangle(278, 483, 606, 5);
            progressBar.Visible = false;
            Controls.Add(progressBar);
            progressLabel = AddLabel(this, "", 278, 489, Muted);
            progressLabel.AutoSize = false;
            progressLabel.AutoEllipsis = true;
            progressLabel.Size = new Size(606, 32);
            progressLabel.Visible = false;
            progressLabel.TextChanged += delegate { progressLabel.Visible = progressLabel.Text.Length > 0; };

            patchButton = MakeButton("Patch my Arc", new Point(712, 516), new Size(172, 46), true);
            patchButton.Click += PatchButtonClick;
            Controls.Add(patchButton);

            launchButton = MakeButton("Launch Arc", new Point(20, 468), new Size(200, 42), false);
            launchButton.Click += LaunchButtonClick;
            header.Controls.Add(launchButton);
            Button toolsButton = MakeButton("Tools  ▾", new Point(20, 519), new Size(200, 42), false);
            header.Controls.Add(toolsButton);
            toolsMenu.ShowImageMargin = false;
            toolsMenu.Items.Add(backupButton);
            toolsMenu.Items.Add(undoButton);
            toolsButton.Click += delegate { toolsMenu.Show(toolsButton, 0, toolsButton.Height); };
            undoButton.Click += UndoButtonClick;
            backupButton.Click += delegate(object sender, EventArgs e)
            {
                using (BackupManagerForm form = new BackupManagerForm())
                {
                    form.ShowDialog(this);
                }
                UpdateBackupPath();
            };
            foreach (Button tool in new Button[] { launchButton, toolsButton })
            {
                tool.BackColor = Color.FromArgb(37, 31, 53);
                tool.ForeColor = Color.White;
                tool.FlatAppearance.BorderColor = Color.FromArgb(56, 49, 76);
            }
            closeButton = MakeButton("Close", new Point(278, 516), new Size(94, 46), false);
            closeButton.Click += delegate(object sender, EventArgs e) { Close(); };
            Controls.Add(closeButton);

            pages = new Panel[] { safety, data, options, backups, AddSection("Review your setup") };
            AddLabel(pages[4], "Arc will still run without security updates.", 4, 48, Alert);
            string[] fields = { "Profile", "Start page", "Existing shortcuts", "Start menu", "Browser icon", "Flow Launcher", "Arc settings backup", "Launch reminder" };
            reviewValues = new Label[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                int y = 86 + 32 * i;
                AddLabel(pages[4], fields[i], 4, y, Muted);
                Label value = AddLabel(pages[4], "", 200, y, Ink);
                value.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
                value.AutoSize = false;
                value.AutoEllipsis = true;
                value.Size = new Size(400, 26);
                reviewValues[i] = value;
            }
            warning = AddLabel(pages[4], "", 4, 356, Color.FromArgb(255, 185, 199));
            warning.AutoSize = false;
            warning.Size = new Size(595, 60);
            warning.Font = new Font("Segoe UI", 10F, FontStyle.Bold);
            back = MakeButton("Back", new Point(278, 516), new Size(100, 46), false);
            next = MakeButton("Next", patchButton.Location, patchButton.Size, true);
            back.Click += delegate { ShowStep(step - 1); };
            next.Click += delegate { ShowStep(step + 1); };
            Controls.Add(back);
            Controls.Add(next);
            tips.AutoPopDelay = 12000;
            tips.SetToolTip(keepRadio, "Use this to keep your current ReArc sign-ins and browsing changes.");
            tips.SetToolTip(copyRadio, "Copies the original Arc data. Any previous copy in the Profile folder is replaced.");
            tips.SetToolTip(cleanRadio, "Uses the separate Profile-Clean folder without importing from Arc.");
            tips.SetToolTip(urlBox, "Enter an HTTP or HTTPS address. Open local files in Arc with Ctrl+O.");
            tips.SetToolTip(shortcutCheck, "Saves the original links so Undo shortcut changes can restore them.");
            tips.SetToolTip(startMenuCheck, "Adds a separate Arc (ReArc) entry to Windows Start.");
            tips.SetToolTip(backupCheck, "Saves small settings files only. This excludes your full browsing profile.");
            tips.SetToolTip(flowCheck, "Routes web searches to ReArc. You will be asked before Flow Launcher restarts.");
            tips.SetToolTip(iconCheck, "To change this later, keep your ReArc profile and patch again. Windows may cache pinned icons.");
            tips.SetToolTip(toolsButton, "Manage backups or restore your original shortcuts.");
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
                UpdateIconPreview();
                origin = data.Left;
                ShowStep(0);
            };
            ResumeLayout(false);
            FormClosing += PatcherFormClosing;
        }

        internal static Button MakeButton(string text, Point location, Size size, bool primary)
        {
            Button button = new RoundedButton();
            button.Text = text;
            button.Location = location;
            button.Size = size;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(66, 61, 84);
            button.Cursor = Cursors.Hand;
            button.BackColor = primary ? Color.FromArgb(119, 72, 232) : Color.FromArgb(39, 37, 52);
            button.ForeColor = Color.White;
            button.Font = new Font("Segoe UI", 10.5F, primary ? FontStyle.Bold : FontStyle.Regular);
            button.UseVisualStyleBackColor = false;
            return button;
        }

        private readonly Panel[] pages;
        private readonly Label[] reviewValues;
        private readonly Label warning;
        private readonly Button next;
        private readonly Button back;
        private readonly ToolTip tips = new ToolTip();
        private readonly System.Windows.Forms.Timer slide = new System.Windows.Forms.Timer();
        private int step;
        private int origin;

        private void UpdateIconPreview()
        {
            Image previous = iconCheck.Image;
            iconCheck.Image = null;
            if (previous != null) previous.Dispose();
            iconCheck.AccessibleDescription = iconCheck.Checked
                ? "On  ·  Ringed ReArc icon on shortcuts and the taskbar"
                : "Off  ·  Original Arc icon on shortcuts and the taskbar";
            string file = Application.ExecutablePath;
            if (!iconCheck.Checked)
            {
                if (arc == null || string.IsNullOrEmpty(arc.ExePath)) return;
                string location = TaskbarIdentity.IconLocation(new PatchOptions { ArcExe = arc.ExePath, UseReArcIcon = false });
                file = location.Substring(0, location.LastIndexOf(','));
            }
            try
            {
                using (Icon preview = Icon.ExtractAssociatedIcon(file))
                    if (preview != null) iconCheck.Image = preview.ToBitmap();
            }
            catch (Exception ex) { Debug.WriteLine(ex.Message); }
            iconCheck.Invalidate();
        }

        private void UpdateBackupPath()
        {
            backupPath.Text = BackupStore.Root;
            tips.SetToolTip(backupPath, backupPath.Text);
        }

        private void DrawSteps(Graphics g)
        {
            using (Font caption = new Font("Segoe UI", 15F, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font number = new Font("Segoe UI", 13F, FontStyle.Bold, GraphicsUnit.Pixel))
            using (StringFormat center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            using (Brush active = new SolidBrush(Color.FromArgb(53, 40, 82)))
            using (Brush accent = new SolidBrush(Color.FromArgb(148, 104, 255)))
            using (Brush muted = new SolidBrush(Muted))
            {
                for (int i = 0; i < stepNames.Length; i++)
                {
                    int y = 93 + i * 48;
                    if (step == i)
                    {
                        using (GraphicsPath highlight = RoundedUI.Shape(new Rectangle(18, y, 204, 46), 14))
                            g.FillPath(active, highlight);
                    }
                    Rectangle circle = new Rectangle(32, y + 10, 26, 26);
                    g.FillEllipse(i <= step ? accent : active, circle);
                    g.DrawString(i < step ? "✓" : (i + 1).ToString(), number, Brushes.White, circle, center);
                    g.DrawString(stepNames[i], caption, i == step ? Brushes.White : muted, 70, y + 13);
                }
            }
        }

        private static void DrawOrbit(Graphics g)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(118, 398); g.ScaleTransform(0.78F, 0.78F);
            g.RotateTransform(-18);
            using (Pen orbit = new Pen(Color.FromArgb(90, 142, 107, 226), 1F))
            using (LinearGradientBrush planet = new LinearGradientBrush(
                new Rectangle(-39, -39, 78, 78), Color.FromArgb(246, 115, 216), Color.FromArgb(50, 26, 145), 85F))
            {
                g.DrawEllipse(orbit, -155, -48, 310, 96);
                g.DrawEllipse(orbit, -180, -66, 360, 132);
                g.FillEllipse(Brushes.Plum, 68, -46, 6, 6);
                g.DrawEllipse(orbit, -88, -15, 176, 30);
                g.FillEllipse(planet, -39, -39, 78, 78);
                g.DrawArc(Pens.Thistle, -88, -15, 176, 30, 0, 180);
            }
            g.Restore(state);
        }

        private void ShowStep(int target)
        {
            if (target > 0 && !acknowledge.Checked) return;
            slide.Stop();
            int direction = Math.Sign(target - step);
            step = target;
            for (int i = 0; i < pages.Length; i++)
            {
                pages[i].Visible = i == step;
            }
            sidebar.Invalidate();
            if (pages[step] == backupCheck.Parent) UpdateBackupPath();
            closeButton.Visible = step == 0;
            back.Visible = step > 0;
            bool review = step == pages.Length - 1;
            next.Visible = !review;
            next.Enabled = acknowledge.Checked;
            next.Text = step == pages.Length - 2 ? "Review  →" : "Continue  →";
            patchButton.Visible = review;
            if (review)
            {
                string profile = keepRadio.Checked ? keepRadio.Text : copyRadio.Checked ? copyRadio.Text : cleanRadio.Text;
                reviewValues[0].Text = profile;
                reviewValues[1].Text = urlBox.Text.Trim();
                reviewValues[2].Text = shortcutCheck.Checked ? "Open ReArc" : "Leave unchanged";
                reviewValues[3].Text = startMenuCheck.Checked ? "Add Arc (ReArc)" : "Skip";
                reviewValues[4].Text = iconCheck.Checked ? "ReArc" : "Original Arc";
                reviewValues[5].Text = flowCheck.Checked ? "Connect web searches" : "Leave unchanged";
                reviewValues[6].Text = backupCheck.Checked ? "Save a snapshot" : "Skip";
                reviewValues[7].Text = reminder.Checked ? "On for shortcut launches" : "Off";
                tips.SetToolTip(reviewValues[1], urlBox.Text.Trim());
                warning.Text = existingProfile && copyRadio.Checked
                    ? "Refreshing replaces the ReArc copy and its saved sign-ins. Go back to keep it."
                    : "Close all Arc windows before you click Patch my Arc.";
            }
            pages[step].Left = origin;
            if (direction != 0 && SystemInformation.IsMenuAnimationEnabled && !SystemInformation.HighContrast)
            {
                pages[step].Left = origin + direction * 28;
                slide.Start();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                toolsMenu.Dispose();
                if (iconCheck != null && iconCheck.Image != null) iconCheck.Image.Dispose();
                slide.Dispose();
                tips.Dispose();
            }
            base.Dispose(disposing);
        }

        private void ShowProfileChoices(bool hasProfile, bool canImport)
        {
            existingProfile = hasProfile;
            keepRadio.Visible = hasProfile;
            keepRadio.Enabled = hasProfile;
            copyRadio.Enabled = canImport;
            if (hasProfile)
            {
                profileHint.Text = "We found your existing ReArc profile.";
                copyRadio.Text = "Refresh from Arc";
                copyRadio.AccessibleDescription = "Replaces your ReArc copy, including saved sign-ins.";
            }
            else
            {
                profileHint.Text = "Choose how to get started. Your original Arc data stays in place.";
                copyRadio.Text = "Import from Arc";
                copyRadio.AccessibleDescription = "Copy your Spaces, history, bookmarks and settings.";
            }
            if (!canImport)
                copyRadio.AccessibleDescription = "No local Arc data was found to import.";

            int gap = (int)Math.Round(keepRadio.Height * 8.0 / 70);
            copyRadio.Top = hasProfile ? keepRadio.Bottom + gap : keepRadio.Top;
            cleanRadio.Top = copyRadio.Bottom + gap;
            startPage.Top = cleanRadio.Bottom + gap * 2;
            if (hasProfile) keepRadio.Checked = true;
            else if (canImport) copyRadio.Checked = true;
            else cleanRadio.Checked = true;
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

            patchButton.Enabled = arc != null && arc.IsSupported;
            if (arc == null)
                arcInfo.Text = "Install Arc for Windows to continue.";
            else if (!arc.IsSupported)
                arcInfo.Text = "Arc " + arc.Version + " found. Requires " + ArcLocator.SupportedVersion + ".";
            else
                arcInfo.Text = "Arc " + arc.Version + " detected";
            if (!patchButton.Enabled) arcInfo.ForeColor = Color.LightPink;

            bool flowAvailable = FlowLauncherIntegration.IsAvailable;
            flowCheck.Visible = flowAvailable;
            flowCheck.Checked = flowAvailable;

            Dictionary<string, string> state = StateStore.Read();
            string currentProfile = StateStore.Get(state, "profile", "Profile");
            bool knownProfile = string.Equals(currentProfile, "Profile", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(currentProfile, "Profile-Clean", StringComparison.OrdinalIgnoreCase);
            bool hasProfile = knownProfile && File.Exists(Path.Combine(installDirectory, currentProfile, "StorableAuthState.json"));
            ShowProfileChoices(hasProfile, arc != null && Directory.Exists(arc.DataDirectory));
            iconCheck.Checked = StateStore.UseReArcIcon(state);
            reminder.Checked = StateStore.Get(state, "remindOnLaunch", "false") == "true";
            SetEngine(EngineInfo.Read(arc));
            if (state.ContainsKey("startUrl") && !string.IsNullOrWhiteSpace(state["startUrl"]))
                urlBox.Text = state["startUrl"];

            launchButton.Enabled = File.Exists(Paths.RuntimePath) && File.Exists(Paths.StatePath);
            launchButton.Visible = launchButton.Enabled;
            undoButton.Enabled = File.Exists(Paths.ShortcutManifestPath);
            progressBar.Value = 0;
            progressLabel.Text = "";
        }

        private void SetBusy(bool busy)
        {
            progressBar.Visible = busy;
            back.Enabled = !busy;
            next.Enabled = !busy && acknowledge.Checked;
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
            iconCheck.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void PatchButtonClick(object sender, EventArgs e)
        {
            if (!acknowledge.Checked) { ShowStep(0); return; }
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
                ShowStep(1);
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
            options.UseReArcIcon = iconCheck.Checked;
            options.RemindOnLaunch = reminder.Checked;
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

        private async void WorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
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
                if (result.UpdatedPins.Count > 0)
                {
                    progressLabel.Text = "Refreshing the taskbar icon…";
                    await PatchEngine.RefreshPins(result);
                }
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

            ShowProfileChoices(true, Directory.Exists(arc.DataDirectory));
            launchButton.Visible = true;
            ShowStep(pages.Length - 1);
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
            if (!closeButton.Enabled || (worker != null && worker.IsBusy))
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
