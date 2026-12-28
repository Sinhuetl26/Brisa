using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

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
        private const string Yt = "https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe";
        private const string YtSha = "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6";
        private const string Ff = "https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip";
        private const string FfSha = "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd";
        private const string NodeBase = "https://nodejs.org/dist/v22.22.0/";
        internal static string Node { get { return Path.Combine(Tools, "node.exe"); } }
        internal static bool NeedsTools()
        {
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

        private static void Publish(string source, string directory, string name)
        {
            string target = Path.Combine(directory, name);
            if (File.Exists(target)) File.Replace(source, target, null);
            else File.Move(source, target);
        }

        internal static void Prepare(Action<string, int> progress) { PrepareIn(Tools, progress); }
        internal static void PrepareIn(string directory, Action<string, int> progress)
        {
            Directory.CreateDirectory(directory);
            string stage = Path.Combine(directory, "stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                string yt = Path.Combine(stage, "yt-dlp.exe"), ff = Path.Combine(stage, "ffmpeg.zip");
                string node = Path.Combine(stage, "node.exe");
                if (!File.Exists(Path.Combine(directory, "yt-dlp.exe")))
                {
                    progress("yt-dlp", 0);
                    Download(Yt, yt, 70L * 1024 * 1024, n => progress("yt-dlp", n));
                    Verify(yt, YtSha);
                    Publish(yt, directory, "yt-dlp.exe");
                }
                if (!File.Exists(Path.Combine(directory, "ffmpeg.exe")) ||
                    !File.Exists(Path.Combine(directory, "ffprobe.exe")))
                {
                    progress("FFmpeg", 0);
                    Download(Ff, ff, 220L * 1024 * 1024, n => progress("FFmpeg", n));
                    Verify(ff, FfSha);
                    using (var zip = ZipFile.OpenRead(ff))
                        foreach (string name in new[] { "ffmpeg.exe", "ffprobe.exe" })
                        {
                            var entry = zip.Entries.Single(e => e.FullName.EndsWith("/bin/" + name, StringComparison.Ordinal));
                            string file = Path.Combine(stage, name);
                            entry.ExtractToFile(file, false);
                            Publish(file, directory, name);
                        }
                }
                if (!File.Exists(Path.Combine(directory, "node.exe")))
                {
                    progress("Node.js", 0);
                    Download(NodeBase + "win-x64/node.exe", node, 100L * 1024 * 1024, n => progress("Node.js", n));
                    Verify(node, "bae898add4643fcf890a83ad8ae56e20dce7e781cab161a53991ceba70c99ffb");
                    Publish(node, directory, "node.exe");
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
