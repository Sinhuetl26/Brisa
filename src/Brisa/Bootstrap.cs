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
            string error;
            using (FileStream hold = OpenToolsRead(out error))
            {
                if (hold == null) return true;
                return !new[] { "yt-dlp.exe", "ffmpeg.exe", "ffprobe.exe", "node.exe" }
                    .All(file => File.Exists(Path.Combine(Tools, file)));
            }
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
                    if (!IsSharingViolation(error)) throw;
                    if (DateTime.UtcNow >= deadline)
                        throw new IOException("Otra instalación de componentes sigue en curso (" + path + ").", error);
                    Thread.Sleep(200);
                }
            }
        }

        private static bool IsSharingViolation(IOException error)
        {
            int code = error.HResult & 0xFFFF;
            return code == 32 || code == 33;
        }

        // Bloqueo compartido: los lectores coexisten entre sí, pero excluyen al publicador.
        private static FileStream AcquireToolsReadLock(string directory, int timeoutMilliseconds)
        {
            string path = SiblingPath(directory, LockSuffix);
            string parent = Path.GetDirectoryName(path);
            if (!String.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
            while (true)
            {
                try
                {
                    if (!File.Exists(path))
                        using (new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite)) { }
                    return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                }
                catch (IOException error)
                {
                    if (!IsSharingViolation(error)) throw;
                    if (DateTime.UtcNow >= deadline)
                        throw new IOException("Otra instalación de componentes sigue en curso (" + path + ").", error);
                    Thread.Sleep(200);
                }
            }
        }

        // Recupera una publicacion interrumpida si hace falta y devuelve el bloqueo
        // compartido que impide mover las herramientas mientras se comprueban o usan.
        internal static FileStream OpenToolsRead(out string error)
        {
            error = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                FileStream hold;
                try { hold = AcquireToolsReadLock(Tools, LockTimeoutMilliseconds); }
                catch (Exception failure) { error = failure.Message; return null; }
                bool pending;
                try
                {
                    string journal = SiblingPath(Tools, PendingSuffix);
                    if (Directory.Exists(journal))
                    {
                        hold.Dispose();
                        error = "La ruta " + journal + " es un directorio.";
                        return null;
                    }
                    pending = File.Exists(journal);
                }
                catch (Exception failure)
                {
                    hold.Dispose();
                    error = failure.Message;
                    return null;
                }
                if (!pending) return hold;
                hold.Dispose();
                try
                {
                    using (FileStream exclusive = AcquireToolsLock(Tools, LockTimeoutMilliseconds))
                        RecoverIn(Tools);
                }
                catch (Exception failure) { error = failure.Message; return null; }
            }
            error = "No se pudo recuperar la publicación pendiente de las herramientas.";
            return null;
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

        // La limpieza posterior a una publicacion confirmada no debe convertirla en fallida.
        private static void TryRemoveStaleBackups(string directory)
        {
            try { RemoveStaleBackups(directory); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void RecoverIn(string directory)
        {
            string pending = SiblingPath(directory, PendingSuffix);
            if (Directory.Exists(pending)) throw new IOException("La ruta " + pending + " es un directorio.");
            if (!File.Exists(pending))
            {
                TryRemoveStaleBackups(directory);
                return;
            }
            string[] lines = File.ReadAllLines(pending);
            if (lines.Length < 2 || lines[0].Trim() != "1")
                throw new IOException("Registro de publicación pendiente no válido: " + pending + ".");
            bool manifestExisted = false, manifestSeen = false;
            var entries = new List<KeyValuePair<string, bool>>();
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("manifest ", StringComparison.Ordinal))
                {
                    string flag = line.Substring(9).Trim();
                    if (manifestSeen || (flag != "0" && flag != "1"))
                        throw new IOException("Registro de publicación pendiente no válido: " + pending + ".");
                    manifestExisted = flag == "1";
                    manifestSeen = true;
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
            if (!manifestSeen)
                throw new IOException("Registro de publicación pendiente no válido: " + pending + ".");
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
            TryRemoveStaleBackups(directory);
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

        private static bool TryParseVersion(string text, out Version value)
        {
            value = null;
            return !String.IsNullOrEmpty(text) && Version.TryParse(text, out value);
        }

        private static bool IsNewerVersion(string candidate, string current)
        {
            Version a, b;
            if (!TryParseVersion(candidate, out a) || !TryParseVersion(current, out b)) return false;
            return a.CompareTo(b) > 0;
        }

        private static bool IsSameVersion(string left, string right)
        {
            Version a, b;
            if (!TryParseVersion(left, out a) || !TryParseVersion(right, out b)) return false;
            return a.CompareTo(b) == 0;
        }

        private static string ParseToolVersion(string output, bool ffmpeg)
        {
            if (String.IsNullOrEmpty(output)) return null;
            string pattern = ffmpeg ? @"(?:ffmpeg|ffprobe) version (\d+(?:\.\d+)+)" : @"(?m)^\s*(\d+(?:\.\d+)+)\s*$";
            Match match = Regex.Match(output, pattern, RegexOptions.CultureInvariant);
            if (!match.Success) return null;
            Version parsed;
            string value = match.Groups[1].Value;
            return Version.TryParse(value, out parsed) ? value : null;
        }

        private static string InspectToolVersion(string path, bool ffmpeg)
        {
            if (!File.Exists(path)) return null;
            try
            {
                var start = new ProcessStartInfo(path, ffmpeg ? "-version" : "--version");
                start.UseShellExecute = false;
                start.CreateNoWindow = true;
                start.RedirectStandardOutput = true;
                start.RedirectStandardError = true;
                using (Process process = Process.Start(start))
                {
                    if (process == null) return null;
                    var output = process.StandardOutput.ReadToEndAsync();
                    var error = process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(10000))
                    {
                        try { process.Kill(); } catch { }
                        process.WaitForExit(2000);
                        return null;
                    }
                    string text = output.Result;
                    error.Wait(1000);
                    return ParseToolVersion(text, ffmpeg);
                }
            }
            catch (Exception) { return null; }
        }

        private static void BackfillVersionsIn(string directory)
        {
            Dictionary<string, string> versions = ReadVersions(directory);
            bool changed = false;
            string ytTarget = Path.Combine(directory, "yt-dlp.exe");
            string ffTarget = Path.Combine(directory, "ffmpeg.exe");
            string ffprobeTarget = Path.Combine(directory, "ffprobe.exe");
            string recorded;
            bool hasYtVersion = versions.TryGetValue("yt-dlp", out recorded) && !String.IsNullOrEmpty(recorded);
            bool hasFfmpegVersion = versions.TryGetValue("ffmpeg", out recorded) && !String.IsNullOrEmpty(recorded);
            if (!hasYtVersion && File.Exists(ytTarget))
            {
                string detected = InspectToolVersion(ytTarget, false);
                if (!String.IsNullOrEmpty(detected)) { versions["yt-dlp"] = detected; changed = true; }
            }
            if (!hasFfmpegVersion && File.Exists(ffTarget) && File.Exists(ffprobeTarget))
            {
                string detected = InspectToolVersion(ffTarget, true);
                string detectedProbe = InspectToolVersion(ffprobeTarget, true);
                // Solo se registra una version comun cuando ambos binarios coinciden.
                if (!String.IsNullOrEmpty(detected) && IsSameVersion(detected, detectedProbe))
                {
                    versions["ffmpeg"] = detected;
                    changed = true;
                }
            }
            if (!changed) return;
            string manifest = SiblingPath(directory, VersionsSuffix);
            if (Directory.Exists(manifest)) throw new IOException("La ruta " + manifest + " es un directorio.");
            var keys = new List<string>(versions.Keys);
            keys.Sort(StringComparer.Ordinal);
            var text = new StringBuilder();
            foreach (string key in keys) text.Append(key).Append('=').Append(versions[key]).Append('\n');
            WriteAtomic(manifest, text.ToString());
        }

        private static void PlanFfmpegRepair(string directory, string stage,
            Dictionary<string, string> sources, Dictionary<string, string> versions)
        {
            string ffTarget = Path.Combine(directory, "ffmpeg.exe");
            string ffprobeTarget = Path.Combine(directory, "ffprobe.exe");
            string ffmpegStage = Path.Combine(stage, "ffmpeg.exe");
            string ffprobeStage = Path.Combine(stage, "ffprobe.exe");
            if (!File.Exists(ffmpegStage) || !File.Exists(ffprobeStage)) return;
            bool ffmpegMissing = !File.Exists(ffTarget);
            bool ffprobeMissing = !File.Exists(ffprobeTarget);
            if (!ffmpegMissing && !ffprobeMissing) return;
            if (ffmpegMissing && ffprobeMissing)
            {
                sources["ffmpeg.exe"] = ffmpegStage;
                sources["ffprobe.exe"] = ffprobeStage;
                versions["ffmpeg"] = FfVersion;
                return;
            }
            string existing = ffmpegMissing ? ffprobeTarget : ffTarget;
            string missingName = ffmpegMissing ? "ffmpeg.exe" : "ffprobe.exe";
            string detected = InspectToolVersion(existing, true);
            if (String.IsNullOrEmpty(detected))
                throw new IOException("No se pudo determinar la versión de FFmpeg instalada; no se reemplazaron los archivos. Vuelve a ejecutar preparar.ps1 o elimina el binario incompleto.");
            if (IsNewerVersion(detected, FfVersion))
                throw new IOException("La versión instalada de FFmpeg (" + detected + ") es más reciente que la disponible (" + FfVersion + ") y falta " + missingName + "; no se reemplazaron los archivos.");
            // Si el binario existente coincide con la versión disponible, se conserva
            // y solo se restaura el compañero. Si es anterior, se publica el par completo.
            if (IsSameVersion(detected, FfVersion))
            {
                sources[missingName] = ffmpegMissing ? ffmpegStage : ffprobeStage;
            }
            else
            {
                sources["ffmpeg.exe"] = ffmpegStage;
                sources["ffprobe.exe"] = ffprobeStage;
            }
            versions["ffmpeg"] = FfVersion;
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
            TryRemoveStaleBackups(directory);
        }

        internal static void Prepare(Action<string, int> progress) { PrepareIn(Tools, progress); }
        internal static void PrepareIn(string directory, Action<string, int> progress)
        {
            Directory.CreateDirectory(directory);
            bool needYt, needFf, needNode;
            using (FileStream exclusive = AcquireToolsLock(directory, LockTimeoutMilliseconds))
            {
                RecoverIn(directory);
                needYt = !File.Exists(Path.Combine(directory, "yt-dlp.exe"));
                needFf = !File.Exists(Path.Combine(directory, "ffmpeg.exe")) ||
                         !File.Exists(Path.Combine(directory, "ffprobe.exe"));
                needNode = !File.Exists(Path.Combine(directory, "node.exe"));
                if (!needYt && !needFf && !needNode)
                {
                    BackfillVersionsIn(directory);
                    return;
                }
            }

            string stage = Path.Combine(directory, "stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                string yt = Path.Combine(stage, "yt-dlp.exe"), ff = Path.Combine(stage, "ffmpeg.zip");
                string node = Path.Combine(stage, "node.exe");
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

                using (FileStream exclusive = AcquireToolsLock(directory, LockTimeoutMilliseconds))
                {
                    RecoverIn(directory);
                    var sources = new Dictionary<string, string>();
                    var versions = new Dictionary<string, string>();
                    string ytTarget = Path.Combine(directory, "yt-dlp.exe");
                    string nodeTarget = Path.Combine(directory, "node.exe");

                    if (!File.Exists(ytTarget) && File.Exists(yt))
                    {
                        sources["yt-dlp.exe"] = yt;
                        versions["yt-dlp"] = YtVersion;
                    }

                    PlanFfmpegRepair(directory, stage, sources, versions);

                    if (!File.Exists(nodeTarget) && File.Exists(node))
                        sources["node.exe"] = node;

                    if (sources.Count > 0) PublishSet(directory, sources, versions);
                    else BackfillVersionsIn(directory);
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
