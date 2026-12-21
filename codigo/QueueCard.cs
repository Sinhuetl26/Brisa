using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;

namespace Brisa
{
    internal sealed class QueueCard : INotifyPropertyChanged
    {
        private bool expanded;
        public event PropertyChangedEventHandler PropertyChanged;
        public string Source { get; private set; }
        public bool IsPlaylist { get; private set; }
        public string Name { get; set; }
        public ObservableCollection<Item> Tracks { get; private set; }
        public bool Expanded
        {
            get { return expanded; }
            set { if (expanded != value) { expanded = value; Refresh(); } }
        }
        public QueueCard(string url, bool playlist)
        {
            Source = url;
            IsPlaylist = playlist;
            Name = playlist ? "Identificando lista…" : url;
            Tracks = new ObservableCollection<Item>();
        }
        public string Header
        {
            get { return !IsPlaylist && Tracks.Count == 1 ? Tracks[0].Title : Name; }
        }
        public string Kind { get { return IsPlaylist ? "PLAYLIST" : "ENLACE"; } }
        public string Summary
        {
            get
            {
                if (!IsPlaylist || (Tracks.Count == 1 && Tracks[0].InspectPlaylist))
                {
                    var first = Tracks.FirstOrDefault();
                    if (first == null) return "";
                    return (first.InspectPlaylist && first.State == "Queued" ? "Esperando para identificar…" : first.Info)
                        + (String.IsNullOrEmpty(first.Percent) ? "" : " · " + first.Percent);
                }
                return Tracks.Count(i => i.State == "Done") + "/" + Tracks.Count + " listos"
                    + Counter("Active", "en curso") + Counter("Queued", "en espera")
                    + Counter("Failed", "con error") + Counter("Canceled", "cancelados");
            }
        }
        private string Counter(string state, string label)
        {
            int count = Tracks.Count(i => i.State == state);
            return count == 0 ? "" : " · " + count + " " + label;
        }
        public double Progress
        {
            get
            {
                if (!IsPlaylist) return Tracks.Count == 0 ? 0 :
                    Tracks[0].State == "Done" ? 100 : Tracks[0].Progress;
                return Tracks.Count == 0 ? 0 : 100.0 * Tracks.Count(i => i.State == "Done") / Tracks.Count;
            }
        }
        public Visibility CancelVisibility { get { return Tracks.Any(i => !i.Finished) ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility RetryVisibility { get { return Tracks.Any(i => i.State == "Failed" || i.State == "Canceled") ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility ActionsVisibility { get { return IsPlaylist ? Visibility.Visible : Visibility.Collapsed; } }
        public void Refresh()
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(String.Empty));
        }
    }
}
