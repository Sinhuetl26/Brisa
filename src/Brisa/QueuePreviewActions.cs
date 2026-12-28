using System;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Brisa
{
    internal sealed partial class MainWindow
    {
        private void PrepareDirectPreview(Item item)
        {
            // Direct URLs use the same confirmation step instead of downloading
            // while playlist metadata is still loading.
            if (item.ThumbnailAddress == null)
            {
                var uri = new Uri(item.Url);
                string leaf = Uri.UnescapeDataString(uri.Segments.LastOrDefault() ?? "").Trim('/');
                int dot = leaf.LastIndexOf('.');
                string extension = dot < 1 ? "" : leaf.Substring(dot);
                if (new[] { ".m4a", ".mp3", ".mp4", ".mov", ".mkv", ".webm", ".ogg", ".wav" }.Contains(extension, StringComparer.OrdinalIgnoreCase))
                    item.SetPreviewTitle(leaf.Substring(0, dot));
            }
            item.AsPreview(FindDownloaded(item.Url, item.Audio, item.Quality, item.Folder));
            item.PropertyChanged += PreviewSelectionChanged;
        }

        private void PreviewSelectionChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName != "Selected") return;
            ScheduleQueueSave();
            QueueBatchRefresh();
        }

        private void RemoveTrack(Item item, bool finish = true)
        {
            if (!items.Contains(item)) return;
            item.PropertyChanged -= PreviewSelectionChanged;
            CancelItem(item);
            // This removes only queue state, never the file or the history
            // that prevents downloading it a second time.
            items.Remove(item);
            var card = item.Card;
            card.Tracks.Remove(item);
            if (card.Tracks.Count == 0) cards.Remove(card);
            else card.Refresh();
            if (finish) FinishRemoval();
        }

        private void FinishRemoval()
        {
            if (pending.Count + lookups.Count == 0) resumeNeeded = false;
            SaveQueue();
            Dispatch();
        }
    }
}
