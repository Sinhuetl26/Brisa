using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Brisa
{
    internal sealed class QueueStore : IDisposable
    {
        private const int MaxBytes = 32 * 1024 * 1024;
        private const int MaxCards = 10000;
        private const int MaxItems = 50000;
        private const int MaxHistory = 100000;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly object gate = new object();
        private readonly string path;
        private readonly string backup;
        private FileStream handle;
        private bool examinedPrimary;
        private bool validPrimary;

        public QueueStore(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory)) throw new ArgumentException("Queue directory is required.", "directory");
            directory = Path.GetFullPath(directory);
            Directory.CreateDirectory(directory);
            path = Path.Combine(directory, "queue.json");
            backup = path + ".bak";
            handle = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        public QueueState Load()
        {
            lock (gate)
            {
                EnsureOpen();
                QueueState state;
                validPrimary = TryRead(path, out state);
                examinedPrimary = true;
                if (validPrimary) return state;
                return TryRead(backup, out state) ? state : new QueueState();
            }
        }

        public void Save(QueueState state)
        {
            lock (gate)
            {
                EnsureOpen();
                if (state == null) throw new ArgumentNullException("state");
                CheckSize(state);
                string json = Serializer().Serialize(state);
                if (Utf8.GetByteCount(json) > MaxBytes) throw new InvalidDataException("Queue exceeds the size limit.");
                byte[] payload = Utf8.GetBytes(json);
                string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        output.Write(payload, 0, payload.Length);
                        output.Flush(true);
                    }
                    if (File.Exists(path))
                    {
                        if (!examinedPrimary)
                        {
                            QueueState unused;
                            validPrimary = TryRead(path, out unused);
                        }
                        // Preserve damaged data, and do not replace a potentially good backup with it.
                        var previous = validPrimary ? backup : path + ".corrupt-" + Guid.NewGuid().ToString("N");
                        File.Replace(temp, path, previous);
                    }
                    else
                    {
                        File.Move(temp, path);
                    }
                    examinedPrimary = true;
                    validPrimary = true;
                }
                finally
                {
                    try { File.Delete(temp); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (handle == null) return;
                handle.Dispose();
                handle = null;
                // Keep the lock filename so another process cannot acquire a different inode.
            }
        }

        private void EnsureOpen()
        {
            if (handle == null) throw new ObjectDisposedException("QueueStore");
        }

        private static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = MaxBytes, RecursionLimit = 16 };
        }

        private static bool TryRead(string filename, out QueueState state)
        {
            state = null;
            try
            {
                using (var input = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (input.Length == 0 || input.Length > MaxBytes) return false;
                    byte[] data = new byte[(int)input.Length];
                    int count = 0;
                    while (count < data.Length)
                    {
                        int read = input.Read(data, count, data.Length - count);
                        if (read == 0) return false;
                        count += read;
                    }
                    if (input.ReadByte() != -1) return false;
                    string json = Utf8.GetString(data);
                    if (json.Length > 0 && json[0] == '\uFEFF') json = json.Substring(1);
                    var serializer = Serializer();
                    var root = serializer.DeserializeObject(json) as IDictionary<string, object>;
                    if (root == null || !root.ContainsKey("Cards") || !root.ContainsKey("History")) return false;
                    state = serializer.ConvertToType<QueueState>(root);
                    CheckSize(state);
                    return true;
                }
            }
            catch (InvalidDataException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (FormatException) { }
            catch (OverflowException) { }
            state = null;
            return false;
        }

        private static void CheckSize(QueueState state)
        {
            if (state == null || state.Cards == null || state.History == null ||
                state.Cards.Count > MaxCards || state.History.Count > MaxHistory)
                throw new InvalidDataException("Queue state is invalid or exceeds capacity.");
            int count = 0;
            foreach (var card in state.Cards)
            {
                if (card == null || card.Items == null || card.Items.Count > MaxItems - count)
                    throw new InvalidDataException("Queue state is invalid or exceeds capacity.");
                count += card.Items.Count;
                foreach (var item in card.Items)
                    if (item == null) throw new InvalidDataException("Queue contains an invalid entry.");
            }
            foreach (var item in state.History)
                if (item == null) throw new InvalidDataException("Queue history contains an invalid entry.");
        }
    }

    public sealed class QueueState
    {
        public List<SavedCard> Cards { get; set; }
        public List<SavedDownload> History { get; set; }
        public QueueState()
        {
            Cards = new List<SavedCard>();
            History = new List<SavedDownload>();
        }
    }

    public sealed class SavedCard
    {
        public int Batch { get; set; }
        public string Source { get; set; }
        public string Title { get; set; }
        public bool Playlist { get; set; }
        public bool Expanded { get; set; }
        public List<SavedItem> Items { get; set; }
        public SavedCard() { Items = new List<SavedItem>(); }
    }

    public sealed class SavedItem
    {
        public string Url { get; set; }
        public string Title { get; set; }
        public string Folder { get; set; }
        public string State { get; set; }
        public string FilePath { get; set; }
        public string Error { get; set; }
        public string Raw { get; set; }
        public string Prefix { get; set; }
        public bool Audio { get; set; }
        public bool Inspect { get; set; }
        public bool? Pick { get; set; }
        public bool Shared { get; set; }
        public bool AutoShared { get; set; }
        public bool Selected { get; set; }
        public int Quality { get; set; }
        public int TrackIndex { get; set; }
        public bool AccessRetried { get; set; }
        public int TrackTotal { get; set; }
        public int Failure { get; set; }
    }

    public sealed class SavedDownload
    {
        public string Source { get; set; }
        public string Prefix { get; set; }
        public string Key { get; set; }
        public string Path { get; set; }
    }
}
