using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Brisa
{
    internal sealed class Downloader
    {
        private static readonly string AppFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Brisa");
        private static readonly string Tools = Path.Combine(AppFolder, "tools");
        private static readonly string YtDlp = Path.Combine(Tools, "yt-dlp.exe");

        public static string MissingTools()
        {
            string error;
            using (FileStream hold = Bootstrap.OpenToolsRead(out error))
            {
                if (hold == null)
                    return L.T("No se pudieron preparar los componentes.") + " " + error;
                return MissingToolsInLock();
            }
        }

        private static string MissingToolsInLock()
        {
            foreach (string name in new[] { "yt-dlp.exe", "ffmpeg.exe", "ffprobe.exe" })
                if (!File.Exists(Path.Combine(Tools, name)))
                    return L.T("Falta {0}.", name);
            return null;
        }

        public static bool ShouldInspect(string url)
        {
            Uri uri;
            return Uri.TryCreate(url, UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) &&
                Playlist.InspectionUrl(uri) != null;
        }

        public Playlist Inspect(string url, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!ShouldInspect(url)) return null;
            string lockError;
            using (FileStream hold = Bootstrap.OpenToolsRead(out lockError))
            {
                if (hold == null)
                    throw new InvalidOperationException(L.T("No se pudieron preparar los componentes.") + " " + lockError);
                string missing = MissingToolsInLock();
                if (missing != null) throw new InvalidOperationException(missing);

                Uri source = Playlist.InspectionUrl(new Uri(url));
                var args = BaseArguments();
                args.AddRange(new[] { "--flat-playlist", "--yes-playlist", "--ignore-errors",
                    "--no-warnings", "--no-check-formats", "--ignore-no-formats-error",
                    "--simulate", "--dump-single-json" });
                string scratch = Path.Combine(AppFolder, "tmp-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(scratch);
                try
                {
                    string json = null, error = null;
                    int code = Execute(BuildCommand(args, source), scratch, scratch, delegate(string text)
                    {
                        if (text.StartsWith("{", StringComparison.Ordinal)) json = text;
                        else if (text.StartsWith("ERROR:", StringComparison.Ordinal)) error = text.Substring(6).Trim();
                    }, token);
                    token.ThrowIfCancellationRequested();
                    // --ignore-errors puede proporcionar una lista útil aunque falle una entrada.
                    if (json == null)
                        throw new DownloadFailure(error == null && code == 0
                            ? L.T("No se pudo leer la lista. Comprueba que el enlace sea público.") : Explain(error, code), error);
                    return Playlist.Parse(json, token);
                }
                catch (Exception)
                {
                    token.ThrowIfCancellationRequested();
                    throw;
                }
                finally { CleanStage(scratch, AppFolder); }
            }
        }

        public string Run(string url, string directory, bool audio, int quality,
            Action<string> line, CancellationToken token, string prefix = "", int trackIndex = 0, int trackTotal = 0)
        {
            token.ThrowIfCancellationRequested();
            if (prefix != null && prefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new ArgumentException(L.T("El prefijo del archivo contiene caracteres no válidos."));
            string lockError;
            using (FileStream hold = Bootstrap.OpenToolsRead(out lockError))
            {
                if (hold == null)
                    throw new InvalidOperationException(L.T("No se pudieron preparar los componentes.") + " " + lockError);
                string missing = MissingToolsInLock();
                if (missing != null) throw new InvalidOperationException(missing);
                Uri uri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out uri) ||
                    (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
                    throw new ArgumentException(L.T("Usa un enlace que empiece por https:// o http://."));

                // Cada descarga, incluidas sus pistas y conversiones, tiene una carpeta privada.
                string folder = Path.GetFullPath(directory);
                string id = Guid.NewGuid().ToString("N");
                string stage = Path.Combine(folder, ".brisa-" + id);
                string scratch = Path.Combine(AppFolder, "tmp-" + id);
                int titleLength = Math.Min(120, 200 - stage.Length);
                if (titleLength < 8) throw new IOException(L.T("Elige una carpeta con una ruta más corta."));
                Directory.CreateDirectory(stage);
                try
                {
                    Directory.CreateDirectory(scratch);
                    string file = null, error = null;
                    var command = Command(uri, audio, quality, titleLength);
                    int code = Execute(command, stage, scratch, delegate(string text)
                    {
                        if (text.StartsWith("FILE|", StringComparison.Ordinal))
                            file = text.Substring(5);
                        else if (text.StartsWith("ERROR:", StringComparison.Ordinal))
                            error = text.Substring(6).Trim();
                        else if (line != null && (text.StartsWith("TITLE|", StringComparison.Ordinal) ||
                                 text.StartsWith("PROG|", StringComparison.Ordinal) ||
                                 text.StartsWith("PROC|", StringComparison.Ordinal)))
                            line(text);
                    }, token);

                    token.ThrowIfCancellationRequested();
                    if (code != 0) throw new DownloadFailure(Explain(error, code), error);
                    string extension = audio ? ".mp3" : ".mp4";
                    if (String.IsNullOrWhiteSpace(file) ||
                        !String.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), stage, StringComparison.OrdinalIgnoreCase) ||
                        !String.Equals(Path.GetExtension(file), extension, StringComparison.OrdinalIgnoreCase) ||
                        !File.Exists(file))
                        throw new IOException(L.T("yt-dlp no generó el archivo {0} esperado.", extension));
                    if (audio && trackIndex > 0) Mp3Track.WriteStaged(file, trackIndex, trackTotal, token);
                    return Publish(file, folder, prefix, token);
                }
                catch (Exception)
                {
                    token.ThrowIfCancellationRequested();
                    throw;
                }
                finally
                {
                    CleanStage(stage, folder);
                    CleanStage(scratch, AppFolder);
                }
            }
        }

        private static List<string> BaseArguments()
        {
            return new List<string> {
                YtDlp, "--ignore-config", "--retries", "0", "--fragment-retries", "0", "--extractor-retries", "0", "--abort-on-unavailable-fragments", "--no-plugin-dirs", "--js-runtimes",
                File.Exists(Bootstrap.Node) ? "node:" + Bootstrap.Node : "node",
                "--ffmpeg-location", Tools, "--encoding", "utf-8", "--color", "never"
            };
        }

        private static StringBuilder Command(Uri url, bool audio, int quality, int titleLength)
        {
            var args = BaseArguments();
            args.AddRange(new[] {
                "--no-playlist", "-I", "1", "--no-overwrites",
                "--windows-filenames", "-o", "%(title)." + titleLength + "s [%(id).24s].%(ext)s",
                "--no-simulate", "--newline", "--progress", "--progress-delta", "0.25",
                "--print", "before_dl:TITLE|%(title)s",
                "--progress-template", "download:PROG|%(progress.status)s|%(progress.downloaded_bytes)s|" +
                    "%(progress.total_bytes,progress.total_bytes_estimate)s|%(progress.speed)s|%(progress.eta)s",
                "--progress-template", "postprocess:PROC|%(progress.status)s",
                "--print", "after_move:FILE|%(filepath)s"
            });
            string q = quality.ToString(CultureInfo.InvariantCulture);
            if (audio)
                args.AddRange(new[] { "-t", "mp3", "--audio-quality", quality > 0 ? q + "K" : "0" });
            else
            {
                args.AddRange(new[] { "--merge-output-format", "mp4", "--remux-video", "mp4",
                    "-S", "res,vcodec:h264,acodec:aac" });
                // Los enlaces directos a un MP4 pueden no publicar su resolución.
                if (quality > 0)
                    args.AddRange(new[] { "-f", "bv*[height<=?" + q + "]+ba/b[height<=?" + q + "]" });
            }
            return BuildCommand(args, url);
        }

        private static StringBuilder BuildCommand(List<string> args, Uri url)
        {
            args.Add("--");
            args.Add(url.AbsoluteUri.Replace("\"", "%22").Replace("\\", "%5C"));
            // Los argumentos son constantes, rutas de archivos o un URI ya escapado. Sin shell.
            return new StringBuilder("\"" + String.Join("\" \"", args) + "\"");
        }

        private static string Explain(string detail, int code)
        {
            if (String.IsNullOrEmpty(detail)) return L.T("yt-dlp terminó con el código {0}. Revisa el enlace.", code);
            if (detail.Contains("Unsupported URL")) return L.T("Este enlace no es compatible con yt-dlp.");
            if (detail.Contains("playlist does not exist") || detail.Contains("playlist is private") ||
                detail.Contains("playlist is unavailable"))
                return L.T("No se puede acceder a esta lista. Comprueba que exista y sea pública.");
            if (detail.Contains("Requested format is not available"))
                return L.T("No hay un formato compatible con esa calidad. Prueba otra resolución.");
            if (detail.Contains("Private video")) return L.T("El vídeo es privado.");
            if (detail.Contains("Sign in")) return L.T("El sitio pide iniciar sesión para acceder a este contenido.");
            if (detail.Contains("HTTP Error 404")) return L.T("No se encontró el contenido del enlace (404).");
            return detail;
        }

        private static string Publish(string file, string folder, string prefix, CancellationToken token)
        {
            string stem = prefix + Path.GetFileNameWithoutExtension(file);
            string extension = Path.GetExtension(file);
            for (int i = 1; ; i++)
            {
                token.ThrowIfCancellationRequested();
                string target = Path.Combine(folder, stem + (i == 1 ? "" : " (" + i + ")") + extension);
                // File.Move es atómico en el mismo volumen y nunca reemplaza un archivo existente.
                try { File.Move(file, target); return target; }
                catch (IOException ex)
                {
                    int error = ex.HResult & 0xffff;
                    if (error != 80 && error != 183 && !Directory.Exists(target)) throw;
                }
            }
        }

        private static void CleanStage(string stage, string parent)
        {
            string fullPath = Path.GetFullPath(stage);
            if (fullPath != Path.Combine(parent, Path.GetFileName(fullPath))) return;
            // El cierre de FFmpeg o el antivirus pueden tardar en soltar un archivo.
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    if (!Directory.Exists(fullPath) || (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
                        return;
                    Directory.Delete(fullPath, true);
                    return;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Thread.Sleep(100);
            }
        }

        // yt-dlp.exe se descomprime al arrancar. Con un TEMP propio también podemos
        // retirar los archivos que su lanzador deja al interrumpir una descarga.
        private static byte[] ChildEnvironment(string scratch)
        {
            var variables = Environment.GetEnvironmentVariables();
            variables["TEMP"] = variables["TMP"] = scratch;
            var entries = new List<string>();
            foreach (System.Collections.DictionaryEntry item in variables)
                entries.Add(item.Key + "=" + item.Value);
            entries.Sort(StringComparer.OrdinalIgnoreCase);
            return Encoding.Unicode.GetBytes(String.Join("\0", entries) + "\0\0");
        }

        // Se inicia suspendido para que el proceso de arranque de yt-dlp no pueda crear
        // ningún hijo antes de entrar en el Job Object. Cerrar el Job cancela todo el árbol.
        private static int Execute(StringBuilder command, string stage, string scratch, Action<string> read, CancellationToken token)
        {
            using (var job = CreateJobObject(IntPtr.Zero, null))
            {
                if (job.IsInvalid) throw new Win32Exception();
                var limits = new JobLimits { LimitFlags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                if (!SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(limits)))
                    throw new Win32Exception();
                token.ThrowIfCancellationRequested();
                ProcessInfo proc;
                using (var output = StartSuspended(command, stage, ChildEnvironment(scratch), out proc))
                {
                    try
                    {
                        if (!AssignProcessToJobObject(job, proc.Process))
                        {
                            var error = new Win32Exception();
                            TerminateProcess(proc.Process, 1);
                            throw error;
                        }
                        using (token.Register(job.Dispose))
                        using (var reader = new StreamReader(output, Encoding.UTF8))
                        {
                            token.ThrowIfCancellationRequested();
                            if (ResumeThread(proc.Thread) == -1) throw new Win32Exception();
                            string text;
                            while ((text = reader.ReadLine()) != null) read(text);
                            int code;
                            if (WaitForSingleObject(proc.Process, -1) != 0 ||
                                !GetExitCodeProcess(proc.Process, out code)) throw new Win32Exception();
                            return code;
                        }
                    }
                    finally
                    {
                        CloseHandle(proc.Thread);
                        CloseHandle(proc.Process);
                    }
                }
            }
        }

        private static readonly object StartLock = new object();

        private static AnonymousPipeServerStream StartSuspended(StringBuilder command, string stage,
            byte[] environment, out ProcessInfo proc)
        {
            // Evita que dos descargas hereden mutuamente sus tuberías durante el arranque.
            lock (StartLock)
            using (var input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable))
            {
                var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
                try
                {
                    var startup = new StartupInfo();
                    startup.Size = Marshal.SizeOf(startup);
                    startup.Flags = 0x100; // STARTF_USESTDHANDLES
                    startup.Input = input.ClientSafePipeHandle.DangerousGetHandle();
                    startup.Output = startup.Error = output.ClientSafePipeHandle.DangerousGetHandle();
                    const int flags = 0x08000000 | 4 | 0x400; // NO_WINDOW | SUSPENDED | UNICODE_ENVIRONMENT
                    if (!CreateProcess(YtDlp, command, IntPtr.Zero, IntPtr.Zero, true, flags,
                        environment, stage, ref startup, out proc)) throw new Win32Exception();
                    input.DisposeLocalCopyOfClientHandle();
                    output.DisposeLocalCopyOfClientHandle();
                    return output;
                }
                catch { output.Dispose(); throw; }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobLimits
        {
            public long ProcessTime, JobTime;
            public int LimitFlags;
            public UIntPtr WorkingSetMin, WorkingSetMax;
            public int ActiveProcesses;
            public UIntPtr Affinity;
            public int Priority, Scheduling;
            public long ReadCount, WriteCount, OtherCount, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemory, JobMemory, PeakProcess, PeakJob;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct StartupInfo
        {
            public int Size;
            public IntPtr Reserved, Desktop, Title;
            public int X, Y, Width, Height, XChars, YChars, Fill, Flags;
            public short ShowWindow, ReservedSize;
            public IntPtr ReservedData, Input, Output, Error;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessInfo
        {
            public IntPtr Process, Thread;
            public int ProcessId, ThreadId;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref JobLimits limits, int size);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcess(string app, StringBuilder command, IntPtr processAttributes,
            IntPtr threadAttributes, bool inherit, int flags, byte[] environment, string directory,
            ref StartupInfo startup, out ProcessInfo process);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int ResumeThread(IntPtr thread);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern int WaitForSingleObject(IntPtr handle, int milliseconds);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr handle, out int code);
        [DllImport("kernel32.dll")]
        private static extern bool TerminateProcess(IntPtr process, int code);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
