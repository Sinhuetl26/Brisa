using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Brisa
{
    internal sealed class QueueCard : INotifyPropertyChanged
    {
        private bool expanded, coverDirty = true;
        private Item coverItem;

        private Item CoverItem
        {
            get
            {
                if (coverDirty)
                {
                    coverItem = Tracks.FirstOrDefault(item => item.ThumbnailAddress != null);
                    coverDirty = false;
                }
                return coverItem;
            }
        }

        public BitmapSource Cover
        {
            get
            {
                var item = CoverItem;
                return item == null ? null : item.GetThumbnail(true);
            }
        }

        internal void ThumbnailReady(Item item)
        {
            if (ReferenceEquals(item, CoverItem)) NotifyCover();
        }

        private void NotifyCover()
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs("Cover"));
        }
        public event PropertyChangedEventHandler PropertyChanged;
        public int Batch { get; set; }
        public string Source { get; private set; }
        public bool IsPlaylist { get; private set; }
        public string Name { get; set; }
        public ObservableCollection<Item> Tracks { get; private set; }
        public bool Expanded
        {
            get { return expanded; }
            set
            {
                if (expanded == value) return;
                expanded = value;
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs("Expanded"));
                if (expanded) foreach (var track in Tracks) track.ThumbnailExpanded();
                Refresh();
            }
        }
        public QueueCard(string url, bool playlist)
        {
            Source = url;
            IsPlaylist = playlist;
            Name = playlist ? "Identificando lista…" : url;
            Tracks = new ObservableCollection<Item>();
            Tracks.CollectionChanged += delegate(object sender, NotifyCollectionChangedEventArgs args)
            {
                // Playlist entries arrive in order. Avoid rescanning the playlist
                // or rebinding its cover for every child appended.
                if (!coverDirty && args.Action == NotifyCollectionChangedAction.Add &&
                    args.NewStartingIndex == Tracks.Count - args.NewItems.Count)
                {
                    if (coverItem != null) return;
                    coverItem = args.NewItems.Cast<Item>().FirstOrDefault(item => item.ThumbnailAddress != null);
                    if (coverItem == null) return;
                }
                else coverDirty = true;
                NotifyCover();
            };
        }
        public string Header
        {
            get { return !IsPlaylist && Tracks.Count == 1 ? Tracks[0].DisplayTitle : (Tracks.Count == 1 && Tracks[0].InspectPlaylist ? L.T(Name) : Name); }
        }
        public string Tooltip
        {
            get { return Tracks.Count == 1 && (!IsPlaylist || Tracks[0].InspectPlaylist) ? Tracks[0].Detail : Source; }
        }
        public string Kind { get { return IsPlaylist ? L.T("PLAYLIST") : L.T("ENLACE"); } }
        public string Summary
        {
            get
            {
                if (!IsPlaylist || (Tracks.Count == 1 && Tracks[0].InspectPlaylist))
                {
                    var first = Tracks.FirstOrDefault();
                    if (first == null) return "";
                    return (first.InspectPlaylist && first.State == "Queued" ? L.T("Esperando para identificar…") : first.Info)
                        + (String.IsNullOrEmpty(first.Percent) ? "" : " · " + first.Percent);
                }
                int previews = Tracks.Count(i => i.State == "Preview");
                if (previews > 0)
                    return L.T("{0}/{1} seleccionadas", Tracks.Count(i => i.State == "Preview" && i.Selected), previews)
                        + (Tracks.Any(i => i.State == "Preview" && i.FilePath != null) ? " · " +
                            L.T("{0} ya descargadas", Tracks.Count(i => i.State == "Preview" && i.FilePath != null)) : "");
                return L.T("{0}/{1} listos", Tracks.Count(i => i.State == "Done"), Tracks.Count(i => i.State != "Skipped"))
                    + Counter("Active", "{0} en curso") + Counter("Queued", "{0} en espera")
                    + Counter("Failed", "{0} con error") + Counter("Canceled", "{0} cancelados") + Counter("Skipped", "{0} omitidas");
            }
        }
        private string Counter(string state, string label)
        {
            int count = Tracks.Count(i => i.State == state);
            return count == 0 ? "" : " · " + L.T(label, count);
        }
        public double Progress
        {
            get
            {
                if (!IsPlaylist) return Tracks.Count == 0 ? 0 :
                    Tracks[0].State == "Done" ? 100 : Tracks[0].Progress;
                int planned = Tracks.Count(i => i.State != "Skipped"); return planned == 0 ? 0 : 100.0 * Tracks.Count(i => i.State == "Done") / planned;
            }
        }
        public Visibility CancelVisibility { get { return Tracks.Any(i => !i.Finished) ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility RetryVisibility { get { return Tracks.Any(i => i.State == "Failed" && i.Failure == FailureKind.Transient) ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility PreviewVisibility { get { return Tracks.Any(i => i.State == "Preview") ? Visibility.Visible : Visibility.Collapsed; } }
        public bool HasSelection { get { return Tracks.Any(i => i.State == "Preview" && i.Selected); } }
        public Visibility ActionsVisibility { get { return IsPlaylist ? Visibility.Visible : PreviewVisibility; } }
        public void Refresh()
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(String.Empty));
        }
    }
}
