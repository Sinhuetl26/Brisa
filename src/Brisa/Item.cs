using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Brisa
{
    // Solo el hilo de la ventana modifica los datos que observa la lista.
    internal sealed partial class Item : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public string State { get; private set; }
        public string Url { get; private set; }
        public string Title { get; private set; }
        public string DisplayTitle
        {
            get
            {
                return String.IsNullOrWhiteSpace(Title) ?
                    (TrackIndex > 0 ? L.T("Video {0}", TrackIndex) : L.T("Enlace de video")) : Title;
            }
        }
        private bool thumbnailRequested, thumbnailDeferred;
        private BitmapSource thumbnail;
        internal Uri ThumbnailAddress { get { return InspectPlaylist ? null : PreviewImages.Address(Url); } }
        public BitmapSource Thumbnail { get { return GetThumbnail(false); } }

        internal BitmapSource GetThumbnail(bool forCover)
        {
            if (thumbnail != null || thumbnailRequested) return thumbnail;
            if (!forCover && Card != null && !Card.Expanded)
            {
                thumbnailDeferred = true;
                return null;
            }
            thumbnailDeferred = false;
            thumbnailRequested = true;
            Uri address = ThumbnailAddress;
            if (address != null) RequestThumbnail(address);
            return thumbnail;
        }

        internal void ThumbnailExpanded()
        {
            if (!thumbnailDeferred || thumbnailRequested) return;
            thumbnailDeferred = false;
            NotifyThumbnail();
        }

        private async void RequestThumbnail(Uri address)
        {
            var image = await PreviewImages.Load(address);
            if (image == null) return;
            thumbnail = image;
            NotifyThumbnail();
            if (Card != null) Card.ThumbnailReady(this);
        }

        private void NotifyThumbnail()
        {
            var handler = PropertyChanged;
            if (handler != null) {
                handler(this, new PropertyChangedEventArgs("Thumbnail"));
                handler(this, new PropertyChangedEventArgs("RowThumbnail"));
            }
        }

        public bool InspectPlaylist { get; set; }
        public FailureKind Failure { get; private set; }
        public string FailureMessage { get; private set; }
        public string RawError { get; private set; }
        private bool selected = true;
        public bool Selected {
            get { return selected; }
            set {
                if (selected == value) return;
                selected = value;
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Selected"));
                if (Card != null) Card.Refresh();
            }
        }
        public int TrackIndex { get; set; }
        public bool AccessRetried { get; set; }
        public int TrackTotal { get; set; }
        public string Prefix { get; set; }
        public QueueCard Card { get; set; }
        public string Folder { get; private set; }
        public bool Audio { get; private set; }
        public int Quality { get; private set; }
        public string FilePath { get; private set; }
        private string infoKey, infoSuffix = "";
        private double bytesDone, bytesTotal, bytesPerSecond;
        public string Info
        {
            get
            {
                if (State == "Failed")
                {
                    string reason = DownloadFailure.Reason(RawError);
                    return reason != null ? L.T(reason) : L.T(infoKey);
                }
                if (infoKey != "Descargando") return L.T(infoKey) + infoSuffix;
                string amount = bytesTotal > 0 ? L.T("{0} de {1}", Size(bytesDone), Size(bytesTotal)) : Size(bytesDone);
                return L.T(infoKey) + "  ·  " + amount + (bytesPerSecond > 0 ? "  ·  " + Size(bytesPerSecond) + "/s" : "");
            }
        }
        private void SetInfo(string key, string suffix = "") { infoKey = key; infoSuffix = suffix; }
        public string Detail { get; private set; }
        public string Percent { get; private set; }
        public double Progress { get; private set; }
        public CancellationTokenSource Stop { get; private set; }
        public bool Finished { get { return State != "Active" && State != "Queued" && State != "Preview"; } }
        private string Format { get { return Audio ? "MP3" : "MP4"; } }

        public Item(string url, string folder, bool audio, int quality)
        {
            Url = url;
            Folder = folder;
            Audio = audio;
            Quality = quality;
            Enqueue();
        }

        public void SetPreviewTitle(string title)
        {
            if (String.IsNullOrWhiteSpace(title)) return;
            string candidate = title.Trim();
            Uri absolute;
            if (Uri.TryCreate(candidate, UriKind.Absolute, out absolute) &&
                (absolute.Scheme == "http" || absolute.Scheme == "https")) return;
            Title = candidate;
        }

        internal void Refresh()
        {
            if (PropertyChanged != null)
                PropertyChanged(this, new PropertyChangedEventArgs(String.Empty));
        }

        public void Enqueue()
        {
            State = "Queued";
            Selected = true;
            Failure = FailureKind.None; RawError = FailureMessage = FilePath = null;
            SetInfo("En espera", "  ·  " + Format);
            Detail = Url;
            Progress = 0;
            Percent = "";
            Refresh();
        }

        internal void AsPreview(string alreadyDownloaded)
        {
            State = "Preview";
            FilePath = alreadyDownloaded;
            Selected = alreadyDownloaded == null;
            if (alreadyDownloaded != null && !RecheckSaved()) return;
            SetInfo(alreadyDownloaded == null ? "Por seleccionar" : "Ya descargada");
            Detail = alreadyDownloaded == null ? Url : alreadyDownloaded + Environment.NewLine + Url;
            Refresh();
        }
        internal bool RecheckSaved()
        {
            if (String.IsNullOrWhiteSpace(FilePath)) return false;
            string parent = Path.GetDirectoryName(FilePath);
            if (String.Equals(Batch.Probe(parent, FilePath), "Done", StringComparison.Ordinal)) return true;
            if (Path.GetFullPath(FilePath).StartsWith(Path.GetFullPath(Folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                Folder = parent;
            CheckFile();
            return false;
        }

        internal void Skip(string alreadyDownloaded)
        {
            State = "Skipped"; FilePath = alreadyDownloaded;
            SetInfo(alreadyDownloaded == null ? "No seleccionada" : "Ya descargada");
            Detail = alreadyDownloaded == null ? Url : alreadyDownloaded + Environment.NewLine + Url;
            Refresh();
        }
        internal void Restore(SavedItem saved)
        {
            Shared = saved.Shared; AutoShared = saved.AutoShared;
            if (saved.State == "Held") Hold();
            else if (saved.State == "Preview") { AsPreview(saved.FilePath); if (State == "Preview") Selected = saved.Selected; }
            else if (saved.State == "Skipped") { Skip(saved.FilePath); if (FilePath != null && !RecheckSaved()) return; }
            else if (saved.State == "Done" || saved.State == "Missing" || saved.State == "Blocked")
            {
                FilePath = saved.FilePath;
                // Older snapshots stored the root rather than the playlist directory.
                if (!saved.Pick.HasValue && !String.IsNullOrEmpty(FilePath) && Path.IsPathRooted(FilePath) &&
                    Path.GetFullPath(FilePath).StartsWith(Path.GetFullPath(Folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    Folder = Path.GetDirectoryName(Path.GetFullPath(FilePath));
                if (!CheckFile()) { Selected = State == "Missing" && saved.State == "Missing" && saved.Pick == true; return; }
                if (Title == Path.GetFileName(saved.FilePath)) Title = null; // Legacy snapshots stored the full filename.
                End(saved.FilePath, null);
            }
            else if (saved.State == "Failed")
            {
                var kind = DownloadFailure.Classify(saved.Raw ?? saved.Error);
                End(null, saved.Error ?? L.T("Error"), kind == FailureKind.Other ? (FailureKind)saved.Failure : kind, saved.Raw);
            }
            else if (saved.State == "Canceled") End(null, null);
            else Enqueue();
            if (State != "Preview") Selected = saved.Pick ?? (State == "Queued" || (State == "Failed" && Failure == FailureKind.Transient));
        }
        internal void Backoff(int seconds)
        {
            SetInfo("Reintentando", " · " + seconds + " s");
            Percent = "";
            Refresh();
        }

        public void Start()
        {
            Stop = new CancellationTokenSource();
            State = "Active";
            SetInfo(InspectPlaylist ? "Leyendo lista…" : "Obteniendo información…");
            Refresh();
        }

        public void Cancel()
        {
            if (State == "Queued" || State == "Preview") End(null, null);
            else if (State == "Active")
            {
                SetInfo("Cancelando…");
                Stop.Cancel();
                Refresh();
            }
        }

        public void End(string path, string error, FailureKind failure = FailureKind.Other, string raw = null)
        {
            if (Stop != null) Stop.Dispose();
            Stop = null;
            Percent = "";
            if (path != null)
            {
                State = "Done";
                FilePath = Detail = path;
                if (Title == null)
                {
                    string stem = Path.GetFileNameWithoutExtension(path);
                    if (!String.IsNullOrEmpty(Prefix) && stem.StartsWith(Prefix, StringComparison.Ordinal))
                        stem = stem.Substring(Prefix.Length);
                    SetPreviewTitle(Regex.Replace(stem, @" \[[^\[\]]{1,24}\](?: \(\d+\))?$", ""));
                }
                SetInfo("Completada", "  ·  " + Format);
                try { infoSuffix += "  ·  " + Size(new FileInfo(path).Length); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            else if (error != null)
            {
                State = "Failed";
                Selected = failure == FailureKind.Transient;
                Failure = failure; RawError = raw; FailureMessage = error;
                SetInfo(failure == FailureKind.Unavailable ? "No disponible" : failure == FailureKind.Transient ? "Error temporal" : "Error");
                Detail = error + (String.IsNullOrWhiteSpace(raw) || raw == error ? "" : Environment.NewLine + raw) + Environment.NewLine + Url;
            }
            else
            {
                State = "Canceled";
                Selected = false;
                SetInfo("Cancelada", "  ·  " + Format);
            }
            Refresh();
        }

        private static double Number(string value)
        {
            double n;
            return Double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out n) &&
                n >= 0 && !Double.IsInfinity(n) ? n : 0;
        }

        private static string Size(double bytes)
        {
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (bytes >= 1024 && i < units.Length - 1) { bytes /= 1024; i++; }
            return bytes.ToString("0.#") + " " + units[i];
        }

        public void Report(string message)
        {
            if (State != "Active" || Stop.IsCancellationRequested) return;
            if (message.StartsWith("TITLE|"))
            {
                string title = message.Substring(6).Trim();
                if (title != "NA") SetPreviewTitle(title);
            }
            else if (message.StartsWith("PROC|"))
            {
                SetInfo(Audio ? "Preparando MP3…" : "Preparando MP4…");
                Progress = 100;
                Percent = "";
            }
            else if (message.StartsWith("PROG|"))
            {
                string[] parts = message.Split('|');
                if (parts.Length < 6) return;
                double done = Number(parts[2]), total = Number(parts[3]), speed = Number(parts[4]);
                Progress = total > 0 ? Math.Min(100, 100 * done / total) : 0;
                Percent = total <= 0 ? "" : Progress > 0 && Progress < 1 ? "<1 %" : Progress.ToString("0") + " %";
                bytesDone = done; bytesTotal = total; bytesPerSecond = speed;
                SetInfo("Descargando");


            }
            Refresh();
        }
    }
}
