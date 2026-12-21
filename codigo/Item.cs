using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading;

namespace Brisa
{
    // Solo el hilo de la ventana modifica los datos que observa la lista.
    internal sealed class Item : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        public string State { get; private set; }
        public string Url { get; private set; }
        public string Title { get; private set; }
        public bool InspectPlaylist { get; set; }
        public int TrackIndex { get; set; }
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
        public bool Finished { get { return State != "Active" && State != "Queued"; } }
        private string Format { get { return Audio ? "MP3" : "MP4"; } }

        public Item(string url, string folder, bool audio, int quality)
        {
            Title = Url = url;
            Folder = folder;
            Audio = audio;
            Quality = quality;
            Enqueue();
        }

        public void SetPreviewTitle(string title)
        {
            if (!String.IsNullOrWhiteSpace(title)) Title = title.Trim();
        }

        internal void Refresh()
        {
            if (PropertyChanged != null)
                PropertyChanged(this, new PropertyChangedEventArgs(String.Empty));
        }

        public void Enqueue()
        {
            State = "Queued";
            SetInfo("En espera", "  ·  " + Format);
            Detail = Url;
            Progress = 0;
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
            if (State == "Queued") End(null, null);
            else if (State == "Active")
            {
                SetInfo("Cancelando…");
                Stop.Cancel();
                Refresh();
            }
        }

        public void End(string path, string error)
        {
            if (Stop != null) Stop.Dispose();
            Stop = null;
            Percent = "";
            if (path != null)
            {
                State = "Done";
                FilePath = Detail = path;
                Title = Path.GetFileName(path);
                SetInfo("Completada", "  ·  " + Format);
                try { infoSuffix += "  ·  " + Size(new FileInfo(path).Length); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            else if (error != null)
            {
                State = "Failed";
                SetInfo("Error", "  ·  " + error);
                Detail = error + Environment.NewLine + Url;
            }
            else
            {
                State = "Canceled";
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
                if (title != "" && title != "NA") Title = title;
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
