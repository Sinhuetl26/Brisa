using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Brisa
{
    internal static class Bootstrap
    {
        internal static readonly string Data =
#if REVISION
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DatosRevision");
#else
            Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Brisa");
        #endif
        internal static readonly string Tools = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Brisa", "tools");
        internal static readonly string InstallDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Brisa");
        private const string YtVersion = "2026.12.12";
        private const string Yt = "https://github.com/yt-dlp/yt-dlp/releases/download/" + YtVersion + "/yt-dlp.exe";
        private const string YtSha = "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6";
        private const string FfVersion = "9.1";
        private const string Ff = "https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-" + FfVersion + "-essentials_build.zip";
        private const string FfSha = "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd";
        private const string NodeBase = "https://nodejs.org/dist/v22.22.0/";
        private const string BackupSuffix = ".brisa-old";
        private const string PendingSuffix = ".pending";
        private const string VersionsSuffix = ".versions";
        private const string LockSuffix = ".lock";
        private const int LockTimeoutMilliseconds = 30000;
        internal static string Node { get { return Path.Combine(Tools, "node.exe"); } }
        internal static bool NeedsTools()
        {
            try { RecoverTools(); }
            catch { return true; }
            return !new[] { "yt-dlp.exe", "ffmpeg.exe", "ffprobe.exe", "node.exe" }
                .All(file => File.Exists(Path.Combine(Tools, file)));
        }

        internal static bool IsInstalled()
        {
            return File.Exists(Path.Combine(InstallDirectory, "Brisa.exe"));
        }

        internal static void InstallForUser()
        {
            InstallForUser(Assembly.GetExecutingAssembly().Location, InstallDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.Programs));
        }

        internal static void InstallForUser(string current, string directory, string programs)
        {
            Directory.CreateDirectory(directory);
            string target = Path.Combine(directory, "Brisa.exe");
            if (!String.Equals(current, target, StringComparison.OrdinalIgnoreCase))
            {
                string stage = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.Copy(current, stage);
                    if (File.Exists(target)) File.Replace(stage, target, null);
                    else File.Move(stage, target);
                }
                finally { if (File.Exists(stage)) File.Delete(stage); }
            }
            if (String.IsNullOrEmpty(programs)) return;
            // Keep the existing desktop shortcut untouched. This is a per-user Start menu entry.
            string shortcut = Path.Combine(programs, "Brisa.lnk");
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            object link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcut });
            Type linkType = link.GetType();
            if (File.Exists(shortcut))
            {
                string existing = Convert.ToString(linkType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, link, null));
                if (!String.Equals(existing, target, StringComparison.OrdinalIgnoreCase))
                {
                    shortcut = Path.Combine(programs, "Brisa (instalado).lnk");
                    link = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { shortcut });
                    linkType = link.GetType();
                }
            }
            linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { target });
            linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { directory });
            linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }

        private static void Download(string url, string target, long max, Action<int> progress)
        {
            Uri address = new Uri(url);
            for (int redirect = 0; redirect < 8; redirect++)
            {
                if (address.Scheme != Uri.UriSchemeHttps || !String.IsNullOrEmpty(address.UserInfo))
                    throw new IOException("Se esperaba un enlace HTTPS oficial.");
                var request = (HttpWebRequest)WebRequest.Create(address);
                request.AllowAutoRedirect = false;
                request.UserAgent = "Brisa/1.0";
                request.Timeout = 25000;
                request.ReadWriteTimeout = 40000;
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    int status = (int)response.StatusCode;
                    if (status == 301 || status == 302 || status == 303 || status == 307 || status == 308)
                    {
                        string location = response.Headers["Location"];
                        if (String.IsNullOrEmpty(location)) break;
                        address = new Uri(address, location);
                        continue;
                    }
                    if (status != 200 || response.ContentLength > max) throw new IOException("No se pudo descargar el componente.");
                    using (var input = response.GetResponseStream())
                    using (var file = File.Create(target))
                    {
                        var buffer = new byte[65536];
                        int size, last = -1;
                        long bytes = 0;
                        while ((size = input.Read(buffer, 0, buffer.Length)) != 0)
                        {
                            bytes += size;
                            if (bytes > max) throw new IOException("El componente supera el tamaño permitido.");
                            file.Write(buffer, 0, size);
                            if (response.ContentLength > 0 && progress != null)
                            {
                                int percent = (int)(bytes * 100 / response.ContentLength);
                                if (percent != last) { last = percent; progress(percent); }
                            }
                        }
                    }
                    return;
                }
            }
            throw new IOException("No se pudo descargar el componente.");
        }

        private static void Verify(string path, string expected)
        {
            using (var sha = SHA256.Create())
            using (var input = File.OpenRead(path))
            {
                string actual = BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
                if (!String.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("La verificación del componente falló.");
            }
        }

        private static string SiblingPath(string directory, string suffix)
        {
            return directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + suffix;
        }

        private static FileStream AcquireToolsLock(string directory, int timeoutMilliseconds)
        {
            string path = SiblingPath(directory, LockSuffix);
            string parent = Path.GetDirectoryName(path);
            if (!String.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
            while (true)
            {
                try
                {
                    return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException error)
                {
                    int code = error.HResult & 0xFFFF;
                    if (code != 32 && code != 33) throw;
                    if (DateTime.UtcNow >= deadline)
                        throw new IOException("Otra instalación de componentes sigue en curso (" + path + ").");
                    Thread.Sleep(200);
                }
            }
        }

        private static void WriteAtomic(string path, string content)
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }

        private static void RemoveStaleBackups(string directory)
        {
            string pending = SiblingPath(directory, PendingSuffix);
            string versions = SiblingPath(directory, VersionsSuffix);
            foreach (string path in new[] { pending + ".tmp", versions + ".tmp", versions + BackupSuffix })
                if (File.Exists(path)) File.Delete(path);
            if (!Directory.Exists(directory)) return;
            foreach (string file in Directory.GetFiles(directory, "*" + BackupSuffix))
                File.Delete(file);
        }

        private static void RecoverIn(string directory)
        {
            string pending = SiblingPath(directory, PendingSuffix);
            if (Directory.Exists(pending)) throw new IOException("La ruta " + pending + " es un directorio.");
            if (!File.Exists(pending))
            {
                RemoveStaleBackups(directory);
                return;
            }
            string[] lines = File.ReadAllLines(pending);
            if (lines.Length < 2 || lines[0].Trim() != "1")
                throw new IOException("Registro de publicación pendiente no válido: " + pending + ".");
            bool manifestExisted = false;
            var entries = new List<KeyValuePair<string, bool>>();
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("manifest ", StringComparison.Ordinal))
                {
                    manifestExisted = line.Substring(9).Trim() == "1";
                }
                else if (line.StartsWith("file ", StringComparison.Ordinal))
                {
                    string rest = line.Substring(5);
                    int split = rest.IndexOf(' ');
                    if (split <= 0) throw new IOException("Registro de publicación pendiente no válido: " + pending + ".");
                    string flag = rest.Substring(0, split);
                    string name = rest.Substring(split + 1);
                    if ((flag != "0" && flag != "1") || name != Path.GetFileName(name) || name == "." || name == "..")
                        throw new IOException("Registro de publicación pendiente no válido: " + pending + ".");
                    entries.Add(new KeyValuePair<string, bool>(name, flag == "1"));
                }
                else
                {
                    throw new IOException("Registro de publicación pendiente no válido: " + pending + ".");
                }
            }
            foreach (var entry in entries)
            {
                string target = Path.Combine(directory, entry.Key);
                string backup = target + BackupSuffix;
                if (Directory.Exists(target))
                    throw new IOException("No se puede restaurar " + entry.Key + ": la ruta " + target + " es un directorio.");
                if (entry.Value)
                {
                    if (File.Exists(backup))
                    {
                        if (File.Exists(target)) File.Delete(target);
                        File.Move(backup, target);
                    }
                }
                else if (File.Exists(target))
                {
                    File.Delete(target);
                }
            }
            string manifest = SiblingPath(directory, VersionsSuffix);
            string manifestBackup = manifest + BackupSuffix;
            if (Directory.Exists(manifest))
                throw new IOException("No se puede restaurar el manifiesto: " + manifest + " es un directorio.");
            if (manifestExisted)
            {
                if (File.Exists(manifestBackup))
                {
                    if (File.Exists(manifest)) File.Delete(manifest);
                    File.Move(manifestBackup, manifest);
                }
            }
            else if (File.Exists(manifest))
            {
                File.Delete(manifest);
            }
            File.Delete(pending);
            RemoveStaleBackups(directory);
        }

        private static Dictionary<string, string> ReadVersions(string directory)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string path = SiblingPath(directory, VersionsSuffix);
            if (Directory.Exists(path)) throw new IOException("La ruta " + path + " es un directorio.");
            if (!File.Exists(path)) return result;
            foreach (string line in File.ReadAllLines(path))
            {
                string trimmed = line.Trim();
                int split = trimmed.IndexOf('=');
                if (split <= 0) continue;
                result[trimmed.Substring(0, split).Trim()] = trimmed.Substring(split + 1).Trim();
            }
            return result;
        }

        private static string ReadInstalledVersion(string directory, string key)
        {
            string value;
            return ReadVersions(directory).TryGetValue(key, out value) ? value : null;
        }

        private static bool IsNewerVersion(string candidate, string current)
        {
            if (String.IsNullOrEmpty(candidate) || String.IsNullOrEmpty(current)) return false;
            Version a, b;
            if (!Version.TryParse(candidate, out a) || !Version.TryParse(current, out b)) return false;
            return a.CompareTo(b) > 0;
        }

        private static void PublishSet(string directory, Dictionary<string, string> sources,
            Dictionary<string, string> manifestUpdates)
        {
            Directory.CreateDirectory(directory);
            string pending = SiblingPath(directory, PendingSuffix);
            string manifest = SiblingPath(directory, VersionsSuffix);
            if (Directory.Exists(pending)) throw new IOException("La ruta " + pending + " es un directorio.");
            if (Directory.Exists(manifest)) throw new IOException("La ruta " + manifest + " es un directorio.");
            var names = new List<string>(sources.Keys);
            names.Sort(StringComparer.Ordinal);
            foreach (string name in names)
            {
                if (name.IndexOfAny(new[] { '/', '\\' }) >= 0 || name == "." || name == "..")
                    throw new IOException("Nombre de archivo no válido: " + name);
                string target = Path.Combine(directory, name);
                if (Directory.Exists(target))
                    throw new IOException("La ruta " + target + " es un directorio; no se puede publicar " + name + ".");
                if (!File.Exists(sources[name]))
                    throw new IOException("Falta " + name + " en el área de preparación.");
            }

            Dictionary<string, string> versions = ReadVersions(directory);
            foreach (var update in manifestUpdates) versions[update.Key] = update.Value;
            var keys = new List<string>(versions.Keys);
            keys.Sort(StringComparer.Ordinal);
            var manifestText = new StringBuilder();
            foreach (string key in keys)
                manifestText.Append(key).Append('=').Append(versions[key]).Append('\n');

            bool manifestExisted = File.Exists(manifest);
            var existed = new Dictionary<string, bool>();
            var journal = new StringBuilder();
            journal.Append("1\n");
            journal.Append("manifest ").Append(manifestExisted ? "1" : "0").Append('\n');
            foreach (string name in names)
            {
                bool present = File.Exists(Path.Combine(directory, name));
                existed[name] = present;
                journal.Append("file ").Append(present ? "1" : "0").Append(' ').Append(name).Append('\n');
            }
            WriteAtomic(pending, journal.ToString());

            try
            {
                foreach (string name in names)
                    if (existed[name])
                        File.Move(Path.Combine(directory, name), Path.Combine(directory, name) + BackupSuffix);
                if (manifestExisted) File.Move(manifest, manifest + BackupSuffix);
                foreach (string name in names)
                    File.Move(sources[name], Path.Combine(directory, name));
                foreach (string name in names)
                {
                    string target = Path.Combine(directory, name);
                    if (!File.Exists(target) || Directory.Exists(target))
                        throw new IOException("No se pudo verificar " + target + " como archivo.");
                }
                WriteAtomic(manifest, manifestText.ToString());
                File.Delete(pending);
            }
            catch (Exception error)
            {
                try
                {
                    RecoverIn(directory);
                }
                catch (Exception rollbackError)
                {
                    throw new IOException(
                        "Fallo al publicar las herramientas y al restaurar las anteriores. Los respaldos quedan en " +
                        directory + " y el registro en " + pending + ". Error original: " + error.Message +
                        ". Error de restauración: " + rollbackError.Message, error);
                }
                throw;
            }
            RemoveStaleBackups(directory);
        }

        internal static void RecoverTools()
        {
            using (FileStream handle = AcquireToolsLock(Tools, LockTimeoutMilliseconds))
                RecoverIn(Tools);
        }

        internal static void Prepare(Action<string, int> progress) { PrepareIn(Tools, progress); }
        internal static void PrepareIn(string directory, Action<string, int> progress)
        {
            Directory.CreateDirectory(directory);
            using (FileStream handle = AcquireToolsLock(directory, LockTimeoutMilliseconds))
                RecoverIn(directory);
            string stage = Path.Combine(directory, "stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                string yt = Path.Combine(stage, "yt-dlp.exe"), ff = Path.Combine(stage, "ffmpeg.zip");
                string node = Path.Combine(stage, "node.exe");
                bool needYt = !File.Exists(Path.Combine(directory, "yt-dlp.exe"));
                bool needFf = !File.Exists(Path.Combine(directory, "ffmpeg.exe")) ||
                              !File.Exists(Path.Combine(directory, "ffprobe.exe"));
                bool needNode = !File.Exists(Path.Combine(directory, "node.exe"));
                if (needYt)
                {
                    progress("yt-dlp", 0);
                    Download(Yt, yt, 70L * 1024 * 1024, n => progress("yt-dlp", n));
                    Verify(yt, YtSha);
                }
                if (needFf)
                {
                    progress("FFmpeg", 0);
                    Download(Ff, ff, 220L * 1024 * 1024, n => progress("FFmpeg", n));
                    Verify(ff, FfSha);
                    using (var zip = ZipFile.OpenRead(ff))
                        foreach (string name in new[] { "ffmpeg.exe", "ffprobe.exe" })
                        {
                            var entry = zip.Entries.Single(e => e.FullName.EndsWith("/bin/" + name, StringComparison.Ordinal));
                            entry.ExtractToFile(Path.Combine(stage, name), false);
                        }
                }
                if (needNode)
                {
                    progress("Node.js", 0);
                    Download(NodeBase + "win-x64/node.exe", node, 100L * 1024 * 1024, n => progress("Node.js", n));
                    Verify(node, "bae898add4643fcf890a83ad8ae56e20dce7e781cab161a53991ceba70c99ffb");
                }
                if (!needYt && !needFf && !needNode) return;

                using (FileStream handle = AcquireToolsLock(directory, LockTimeoutMilliseconds))
                {
                    RecoverIn(directory);
                    var sources = new Dictionary<string, string>();
                    var versions = new Dictionary<string, string>();
                    if (needYt && !File.Exists(Path.Combine(directory, "yt-dlp.exe")))
                    {
                        if (IsNewerVersion(ReadInstalledVersion(directory, "yt-dlp"), YtVersion))
                            throw new IOException("Hay una versión más reciente de yt-dlp instalada; no se reemplaza.");
                        sources["yt-dlp.exe"] = yt;
                        versions["yt-dlp"] = YtVersion;
                    }
                    if (needFf && (!File.Exists(Path.Combine(directory, "ffmpeg.exe")) ||
                                  !File.Exists(Path.Combine(directory, "ffprobe.exe"))))
                    {
                        if (IsNewerVersion(ReadInstalledVersion(directory, "ffmpeg"), FfVersion))
                            throw new IOException("Hay una versión más reciente de FFmpeg instalada; no se reemplaza.");
                        sources["ffmpeg.exe"] = Path.Combine(stage, "ffmpeg.exe");
                        sources["ffprobe.exe"] = Path.Combine(stage, "ffprobe.exe");
                        versions["ffmpeg"] = FfVersion;
                    }
                    if (needNode && !File.Exists(Path.Combine(directory, "node.exe")))
                        sources["node.exe"] = node;
                    if (sources.Count > 0) PublishSet(directory, sources, versions);
                }
            }
            finally
            {
                foreach (string file in Directory.GetFiles(stage))
                    try { File.Delete(file); } catch (IOException) { }
                try { Directory.Delete(stage); } catch (IOException) { }
            }
        }
    }
}
