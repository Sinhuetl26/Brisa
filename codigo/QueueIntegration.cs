using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Threading;

namespace Brisa
{
    internal sealed partial class MainWindow
    {
        private QueueStore queueStore;
        private readonly DispatcherTimer queueSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly List<SavedDownload> downloadHistory = new List<SavedDownload>();
        private readonly HashSet<Item> pauseAtExit = new HashSet<Item>();
        private bool resumeNeeded;

        private void SetupQueue(string storage)
        {
            Click("ResumeQueue", delegate { resumeNeeded = false; Dispatch(); });
            if (storage == null) return;
            try
            {
                queueStore = new QueueStore(storage);
                var state = queueStore.Load();
                if (state.History != null) downloadHistory.AddRange(state.History.Where(h => h != null && h.Key != null && h.Path != null));
                if (state.Cards != null) foreach (var entry in state.Cards)
                {
                    if (entry == null || !IsUrl(entry.Source) || entry.Items == null) continue;
                    var card = new QueueCard(entry.Source, entry.Playlist) { Batch = Math.Max(0, entry.Batch), Name = entry.Title, Expanded = entry.Expanded };
                    foreach (var saved in entry.Items)
                    {
                        if (saved == null || !IsUrl(saved.Url) || String.IsNullOrWhiteSpace(saved.Folder) ||
                            !Path.IsPathRooted(saved.Folder)) continue;
                        var item = new Item(saved.Url, saved.Folder, saved.Audio, saved.Quality) {
                            InspectPlaylist = saved.Inspect, TrackIndex = saved.TrackIndex, TrackTotal = saved.TrackTotal, AccessRetried = saved.AccessRetried, Prefix = saved.Prefix ?? "",
                            Selected = saved.Selected, Card = card
                        };
                        item.SetPreviewTitle(saved.Title);
                        card.Tracks.Add(item);
                        items.Add(item);
                        item.Restore(saved);
                        if (item.State == "Queued" && !item.Selected) item.Hold();
                        if (item.State == "Queued")
                        {
                            if (item.InspectPlaylist) lookups.AddLast(item);
                            else pending.AddLast(item);
                        }
                        item.PropertyChanged += PreviewSelectionChanged;
                    }
                    if (card.Tracks.Count > 0)
                    {
                        cards.Add(card);
                        card.PropertyChanged += (s, e) => { if (e.PropertyName == "Expanded") ScheduleQueueSave(); };
                    }
                }
                resumeNeeded = pending.Count + lookups.Count > 0;
            }
            catch (Exception error)
            {
                // Never overwrite a partially loaded snapshot on closing.
                if (queueStore != null) queueStore.Dispose();
                queueStore = null;
                throw new IOException(L.T("No se pudo abrir la cola guardada."), error);
            }
            queueSave.Tick += delegate { queueSave.Stop(); SaveQueue(); };
            View.Closed += delegate
            {
                queueSave.Stop();
                SaveQueue();
                if (queueStore != null) queueStore.Dispose();
            };
            UpdateQueue();
        }

        private void ScheduleQueueSave()
        {
            if (queueStore == null || queueSave.IsEnabled) return;
            queueSave.Start();
        }

        internal void SaveQueue()
        {
            if (queueStore == null) return;
            try
            {
                var state = new QueueState();
                foreach (var card in cards)
                {
                    var entry = new SavedCard { Batch = card.Batch, Source = card.Source, Title = card.Name, Playlist = card.IsPlaylist, Expanded = card.Expanded };
                    foreach (var item in card.Tracks)
                    {
                        string status = item.State;
                        if (status == "Active" || (status == "Canceled" && pauseAtExit.Contains(item))) status = "Queued";
                        entry.Items.Add(new SavedItem {
                            Url = item.Url, Folder = item.Folder, Title = item.Title, Audio = item.Audio, Quality = item.Quality,
                            Inspect = item.InspectPlaylist, TrackIndex = item.TrackIndex, TrackTotal = item.TrackTotal, AccessRetried = item.AccessRetried, Prefix = item.Prefix,
                            State = status, Pick = status == "Queued" && pauseAtExit.Contains(item) ? true : item.Selected, Shared = item.Shared, AutoShared = item.AutoShared, Selected = item.Selected, FilePath = item.FilePath,
                            Error = item.FailureMessage, Raw = item.RawError, Failure = (int)item.Failure
                        });
                    }
                    state.Cards.Add(entry);
                }
                state.History.AddRange(downloadHistory.Skip(Math.Max(0, downloadHistory.Count - 20000)));
                queueStore.Save(state);
            }
            catch (Exception error) { Notice(L.T("No se pudo guardar la cola.") + " " + error.Message); }
        }

        internal static string MediaKey(string value, bool audio, int quality)
        {
            var uri = new Uri(value);
            var video = Playlist.YoutubeVideoUrl(uri);
            string key = video == null ? uri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped)
                : "youtube:" + video.Query.Substring(3);
            return (audio ? "mp3:" : "mp4:") + quality.ToString(CultureInfo.InvariantCulture) + ":" + key;
        }

        private string FindDownloaded(string url, bool audio, int quality, string root, string source = null, string prefix = null)
        {
            try
            {
                string key = MediaKey(url, audio, quality);
                string folder = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                for (int i = downloadHistory.Count - 1; i >= 0; i--)
                {
                    var entry = downloadHistory[i];
                    if (entry.Key != key || !Path.IsPathRooted(entry.Path) ||
                        !Path.GetFullPath(entry.Path).StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
                    // New records store the intended source and playlist position. Legacy records
                    // may only match an exact direct destination, never a different subfolder.
                    if (source != null && (entry.Source != source || entry.Prefix != prefix)) continue;
                    if (!String.Equals(Path.GetExtension(entry.Path), audio ? ".mp3" : ".mp4", StringComparison.OrdinalIgnoreCase)) continue;
                    if (source == null && !String.Equals(Path.GetDirectoryName(entry.Path),
                        folder.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) continue;
                    return entry.Path;
                }
            }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            return null;
        }

        private void RecordDownload(Item item, string path)
        {
            if (String.IsNullOrEmpty(path) || item.InspectPlaylist) return;
            string key = MediaKey(item.Url, item.Audio, item.Quality);
            downloadHistory.RemoveAll(h => h.Key == key && String.Equals(h.Path, path, StringComparison.OrdinalIgnoreCase));
            downloadHistory.Add(new SavedDownload { Key = key, Path = path, Source = item.Card.IsPlaylist ? item.Card.Source : null, Prefix = item.Prefix });
        }

        private void StartSelected(QueueCard card)
        {
            QueueSelected(card);
            Dispatch();
        }

        private void QueueSelected(QueueCard card)
        {
            var preview = card.Tracks.Where(i => i.State == "Preview").ToArray();
            if (!preview.Any(i => i.Selected)) return;
            foreach (var track in preview)
            {
                if (track.Selected) Enqueue(track);
                else track.Skip(track.FilePath);
            }
            card.Refresh();
        }
    }
}
