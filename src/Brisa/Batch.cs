using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Media.Imaging;

namespace Brisa
{
    internal static class Batch
    {
        // Never fold URL paths or query strings. Only the Windows destination is case insensitive.
        internal static string Identity(Item item)
        {
            return MainWindow.MediaKey(item.Url, item.Audio, item.Quality);
        }

        internal static string Target(Item item)
        {
            return Path.GetFullPath(item.Folder).TrimEnd('\\').ToUpperInvariant() + "|" +
                (item.Prefix ?? "") + "|" + Identity(item);
        }

        internal static string Probe(string folder, string file)
        {
            try
            {
                if (String.IsNullOrWhiteSpace(file) || !Path.IsPathRooted(file) || String.IsNullOrEmpty(Path.GetDirectoryName(Path.GetFullPath(file))) ||
                    !String.Equals(Path.GetDirectoryName(Path.GetFullPath(file)).TrimEnd('\\'), Path.GetFullPath(folder).TrimEnd('\\'),
                        StringComparison.OrdinalIgnoreCase)) return "Blocked";
                // Check the parent first. An unmounted volume is not evidence of a missing file.
                var parent = File.GetAttributes(folder);
                if ((parent & FileAttributes.Directory) == 0 || (parent & FileAttributes.ReparsePoint) != 0)
                    return "Blocked";
                try
                {
                    if ((File.GetAttributes(file) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                        return "Blocked";
                    using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete)) return stream.Length > 0 ? "Done" : "Blocked";
                }
                catch (FileNotFoundException) { return "Missing"; }
            }
            catch (Exception e)
            {
                if (!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException ||
                    e is NotSupportedException || e is System.Security.SecurityException)) throw;
                return "Blocked";
            }
        }

        internal static bool Attention(Item i)
        {
            return i.State == "Missing" || i.State == "Blocked" || i.State == "Failed";
        }

        internal static bool CanPick(Item i)
        {
            return i.State == "Preview" || i.State == "Queued" && !i.Dispatched || i.State == "Held" ||
                i.State == "Missing" || i.State == "Canceled" ||
                (i.State == "Failed" && i.Failure != FailureKind.Unavailable && i.Failure != FailureKind.Forbidden && i.Failure != FailureKind.Local);
        }

        internal static bool Wanted(Item i) { return CanPick(i) && i.Selected; }

        internal static bool Match(Item i, string filter)
        {
            switch (filter)
            {
                case "attention": return Attention(i);
                case "waiting": return i.State == "Queued" || i.State == "Held";
                case "shared": return i.Shared;
                case "saved": return i.FilePath != null && (i.State == "Preview" || i.State == "Skipped");
                case "all": return true;
                default: return i.State == filter;
            }
        }
    }

    internal sealed partial class Item
    {
        private bool singleOrigin;
        public string RowOrigin { get { return singleOrigin ? "" : SourceLabel; } }
        internal void SetSingleOrigin(bool value) { if (value != singleOrigin) { singleOrigin = value; Refresh(); } }
        public bool Shared { get; set; }
        public bool AutoShared { get; set; }
        internal bool Dispatched;
        internal void SetDispatched(bool value) { if (Dispatched != value) { Dispatched = value; Refresh(); } }
        public string SourceLabel { get { return Card.IsPlaylist ? Card.Header : L.T("Individuales"); } }
        public string NumberLabel { get { return TrackIndex > 0 ? TrackIndex.ToString("00") : ""; } }
        public string OutputFormat { get { return Format; } }
        public string StatusText
        {
            get
            {
                switch (State)
                {
                    case "Missing": return L.T("Ausente");
                    case "Blocked": return L.T("Sin acceso");
                    case "Held": return L.T("Pendiente");
                    case "Skipped": if (Shared) return L.T("Compartida"); return Info;
                    case "Preview": return L.T(FilePath != null ? "Ya descargada" : Shared ? "Compartida" : "Nueva");
                    case "Done": return "✓";
                    case "Active": return String.IsNullOrEmpty(Percent) ? Info : Percent;
                    case "Failed":
                        if (Failure == FailureKind.Forbidden) return L.T("Acceso rechazado");
                        if (Failure == FailureKind.Local) return L.T("Archivo local");
                        if (Failure == FailureKind.Unavailable) return L.T("No disponible");
                        return Info;
                    default: return Info;
                }
            }
        }
        public string AccessibleState { get { return State == "Done" ? L.T("Presente") : State == "Failed" ? FailureMessage : StatusText; } }
        public bool Pickable { get { return Batch.CanPick(this); } }
        public BitmapSource RowThumbnail { get { return GetThumbnail(true); } }
        internal bool CheckFile()
        {
            string before = State;
            State = Batch.Probe(Folder, FilePath);
            if (before != State) Selected = false;
            Detail = L.T(State == "Missing" ? "Ausente" : State == "Done" ? "Presente" : "Sin acceso")
                + Environment.NewLine + FilePath;
            Refresh();
            return State == "Done";
        }
        internal void Hold()
        {
            Dispatched = false;
            State = "Held";
            SetInfo("Pendiente");
            Refresh();
        }
    }

    // The dispatcher owns admission. The lock also protects independent callers in stress tests.
    internal sealed class Reservations
    {
        readonly HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
        internal bool Acquire(Item i) { lock (keys) return keys.Add(Batch.Target(i)); }
        internal void Release(Item i) { lock (keys) keys.Remove(Batch.Target(i)); }
    }
}
