using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Brisa
{
    internal sealed class MainWindow
    {
        private static readonly int[] Limits = Enumerable.Range(1, 25).ToArray();
        private static readonly int[] Heights = { 0, 2160, 1440, 1080, 720, 480, 360 };
        private static readonly int[] Bitrates = { 320, 256, 192, 128 };
        private readonly ObservableCollection<Item> items = new ObservableCollection<Item>();
        private readonly LinkedList<Item> pending = new LinkedList<Item>();
        private readonly LinkedList<Item> lookups = new LinkedList<Item>();
        private readonly ObservableCollection<QueueCard> cards = new ObservableCollection<QueueCard>();
        private readonly HashSet<Item> active = new HashSet<Item>();
        private readonly DispatcherTimer pump = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        private readonly TextBox links;
        private readonly ComboBox parallel, quality;
        private readonly RadioButton audio;
        private readonly ListBox list;
        private readonly string settings;
        private string folder;
        private int videoIndex, audioIndex = 2;
        private bool closing;
        public Window View { get; private set; }

        [STAThread]
        public static void Main()
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES");
            try
            {
                var app = new Application();
                app.Run(new MainWindow().View);
            }
            catch (Exception e)
            {
                MessageBox.Show(e.GetBaseException().Message, "Brisa", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static Stream Resource(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        }

        private T Find<T>(string name) where T : FrameworkElement
        {
            return (T)View.FindName(name);
        }

        private void Click(string name, Action action)
        {
            Find<Button>(name).Click += delegate { action(); };
        }

        public MainWindow(string testFolder = null)
        {
            using (var stream = Resource("Main.xaml")) View = (Window)XamlReader.Load(stream);
            using (var stream = Resource("brisa.ico"))
            {
                var icon = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                View.Icon = icon.Frames.First();
                Find<Image>("Logo").Source = icon.Frames.OrderByDescending(f => f.PixelWidth).First();
            }
            using (var stream = Resource("Landscape.xaml"))
            {
                var banner = (Canvas)XamlReader.Load(stream);
                Landscape.AddForest((Canvas)banner.FindName("Trees"));
                Find<Grid>("Scenery").Children.Add(banner);
            }
            Rect screen = SystemParameters.WorkArea;
            View.Height = Math.Min(View.Height, screen.Height - 24);
            View.Width = Math.Min(View.Width, screen.Width - 24);
            links = Find<TextBox>("Links");
            parallel = Find<ComboBox>("Parallel");
            quality = Find<ComboBox>("Quality");
            audio = Find<RadioButton>("Audio");
            list = Find<ListBox>("QueueList");
            list.ItemsSource = cards;
            list.Tag = 680.0;
            list.SizeChanged += delegate { LayoutCards(); };
            parallel.ItemsSource = Limits.Select(n => n == 10 ? "Equilibrado · 10" :
                n == 25 ? "Máximo · 25" : n + " en paralelo").ToArray();
            parallel.SelectedIndex = 9;
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRowAction));
            if (testFolder == null)
            {
                settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Brisa", "preferencias-mosaico.txt");
                folder = Folders.Downloads();
                LoadSettings();
            }
            else folder = testFolder;
            SetDestination(folder);
            SetQuality();
            pump.Tick += delegate { Dispatch(); };
            parallel.SelectionChanged += delegate { Dispatch(); };
            audio.Checked += delegate { videoIndex = quality.SelectedIndex; SetQuality(); };
            audio.Unchecked += delegate { audioIndex = quality.SelectedIndex; SetQuality(); };
            links.TextChanged += delegate { UpdateInput(); };
            links.GotKeyboardFocus += delegate { Find<Border>("InputFrame").BorderBrush = Brushes.LightSeaGreen; };
            links.LostKeyboardFocus += delegate { Find<Border>("InputFrame").BorderBrush = (Brush)View.Resources["Line"]; };
            Find<Border>("InputFrame").MouseLeftButtonDown += delegate { links.Focus(); };
            View.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    e.Handled = true;
                    Submit();
                }
            };
            Click("Paste", Paste);
            Click("ClearLinks", delegate { links.Clear(); links.Focus(); });
            Click("Choose", ChooseFolder);
            Click("OpenFolder", delegate { Explore(folder, false); });
            Click("Download", Submit);
            Click("CancelAll", CancelAll);
            Click("ClearDone", ClearDone);
            Click("Minimize", delegate { View.WindowState = WindowState.Minimized; });
            Click("Maximize", delegate {
                View.WindowState = View.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            });
            Click("Exit", View.Close);
            View.StateChanged += delegate
            {
                bool large = View.WindowState == WindowState.Maximized;
                Find<Button>("Maximize").Content = large ? "\uE923" : "\uE922";
                Find<Button>("Maximize").ToolTip = large ? "Restaurar" : "Maximizar";
                ((Grid)View.Content).Margin = large ? new Thickness(7) : new Thickness(0);
            };
            View.SizeChanged += delegate
            {
                bool compact = View.ActualHeight < 712;
                ((RowDefinition)View.FindName("HeaderRow")).Height = new GridLength(compact ? 74 : 88);
                Find<Border>("EmptyIcon").Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                links.Height = compact ? 48 : 64;
                System.Windows.Shell.WindowChrome.GetWindowChrome(View).CaptionHeight = compact ? 65 : 76;
            };
            View.Closing += OnClosing;
            UpdateAction();
            Notice(Downloader.MissingTools());
        }

        private void SetQuality()
        {
            bool mp3 = audio.IsChecked == true;
            quality.ItemsSource = mp3 ? Bitrates.Select(n => n + " kbps").ToArray()
                : Heights.Select(n => n == 0 ? "Mejor disponible" : "Hasta " + n + "p").ToArray();
            quality.SelectedIndex = mp3 ? audioIndex : videoIndex;
        }

        private void SetDestination(string path)
        {
            folder = path;
            var label = Find<TextBlock>("Destination");
            label.Text = folder;
            label.ToolTip = "Guardar en " + folder;
        }

        private void ChooseFolder()
        {
            try
            {
                string path = Folders.Choose(View, folder);
                if (!String.IsNullOrEmpty(path)) SetDestination(path);
            }
            catch (Exception e) { Notice(e.Message); }
        }

        private void Explore(string path, bool file)
        {
            try
            {
                if (!file) Directory.CreateDirectory(path);
                else if (!File.Exists(path)) { Notice("El archivo ya no está en esa carpeta."); return; }
                var args = (file ? "/select," : "") + "\"" + path + (path.EndsWith("\\") ? "\\" : "") + "\"";
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    "explorer.exe"), args) { UseShellExecute = false });
            }
            catch (Exception e) { Notice(e.Message); }
        }

        private void Paste()
        {
            try
            {
                string text = Clipboard.GetText().Trim();
                if (text == "") { Notice("Copia uno o varios enlaces para pegarlos aquí."); return; }
                links.AppendText((String.IsNullOrWhiteSpace(links.Text) ? "" : Environment.NewLine) + text);
                links.CaretIndex = links.Text.Length;
                links.ScrollToEnd();
                links.Focus();
            }
            catch (System.Runtime.InteropServices.ExternalException) { Notice("No se pudo leer el portapapeles. Inténtalo de nuevo."); }
        }

        private static bool IsUrl(string text)
        {
            Uri uri;
            return Uri.TryCreate(text, UriKind.Absolute, out uri) && !String.IsNullOrEmpty(uri.Host) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
        }

        private string[] Tokens()
        {
            return links.Text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        }

        private void UpdateInput()
        {
            Notice(null);
            int n = Tokens().Where(IsUrl).Distinct(StringComparer.Ordinal).Count();
            Find<TextBlock>("Placeholder").Visibility = links.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("ClearLinks").Visibility = links.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            UpdateAction();
            Find<TextBlock>("LinkCount").Text = n == 0 ? "" : n == 1 ? "1 detectado" : n + " detectados";
        }

        private void Notice(string message)
        {
            var notice = Find<TextBlock>("Notice");
            notice.Text = message ?? "";
            notice.Visibility = String.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Submit()
        {
            string missing = Downloader.MissingTools();
            if (missing != null) { Notice(missing); return; }
            var tokens = Tokens();
            var urls = tokens.Where(IsUrl).Distinct(StringComparer.Ordinal).ToArray();
            if (urls.Length == 0)
            {
                Notice("Pega al menos un enlace que empiece por https:// o http://.");
                links.Focus();
                return;
            }
            bool mp3 = audio.IsChecked == true;
            int q = (mp3 ? Bitrates : Heights)[quality.SelectedIndex];
            foreach (string url in urls)
            {
                bool inspect = Downloader.ShouldInspect(url);
                var group = new QueueCard(url, inspect);
                var item = new Item(url, folder, mp3, q) { InspectPlaylist = inspect, Card = group };
                group.Tracks.Add(item);
                group.Expanded = !inspect;
                cards.Add(group);
                items.Add(item);
                Enqueue(item);
            }
            links.Clear();
            if (tokens.Any(s => !IsUrl(s))) Notice("Se añadió lo válido y se omitió el texto que no era un enlace.");
            Dispatch();
        }

        private void Enqueue(Item item)
        {
            item.Enqueue();
            if (item.InspectPlaylist)
            {
                item.Card.Name = "Identificando lista…";
                lookups.AddLast(item);
            }
            else pending.AddLast(item);
            item.Card.Refresh();
        }

        internal Item[] Snapshot() { return items.ToArray(); }
        internal QueueCard[] CardsSnapshot() { return cards.ToArray(); }
        internal int ParallelLimit { get { return parallel.SelectedIndex < 0 ? 10 : Limits[parallel.SelectedIndex]; } }

        private void Dispatch()
        {
            if (closing) return;
            int lookupCount = active.Count(i => i.InspectPlaylist);
            while (lookups.Count > 0 && lookupCount < 2)
            {
                var item = lookups.First.Value;
                lookups.RemoveFirst();
                active.Add(item);
                lookupCount++;
                Run(item);
            }
            int downloads = active.Count - lookupCount;
            int burst = 5;
            int limit = ParallelLimit;
            while (pending.Count > 0 && downloads < limit && burst-- > 0)
            {
                var item = pending.First.Value;
                pending.RemoveFirst();
                active.Add(item);
                downloads++;
                Run(item);
            }
            pump.IsEnabled = pending.Count > 0 && downloads < limit;
            UpdateQueue();
        }

        private void ExpandPlaylist(Item marker, Playlist playlist)
        {
            string destination = playlist.CreateFolder(marker.Folder);
            int width = Math.Max(2, playlist.Links.Count.ToString(CultureInfo.InvariantCulture).Length);
            var group = marker.Card;
            group.Name = String.IsNullOrWhiteSpace(playlist.Title) ? "Playlist" : playlist.Title;
            var tracks = new List<Item>();
            for (int i = 0; i < playlist.Links.Count; i++)
            {
                var track = new Item(playlist.Links[i], destination, marker.Audio, marker.Quality);
                track.SetPreviewTitle(playlist.Titles[i]);
                track.TrackIndex = i + 1;
                track.Prefix = track.TrackIndex.ToString("D" + width, CultureInfo.InvariantCulture) + " - ";
                track.Card = group;
                tracks.Add(track);
            }
            // Keep the same card and user expansion state as the metadata arrives.
            int index = items.IndexOf(marker);
            items.RemoveAt(index);
            group.Tracks.Remove(marker);
            foreach (var track in tracks)
            {
                items.Insert(index++, track);
                group.Tracks.Add(track);
                pending.AddLast(track);
            }
            group.Refresh();
        }

        private async void Run(Item item)
        {
            item.Start();
            item.Card.Refresh();
            var cancel = item.Stop;
            string path = null, error = null;
            try
            {
                if (item.InspectPlaylist)
                {
                    var playlist = await Task.Factory.StartNew(() => new Downloader().Inspect(item.Url, cancel.Token),
                        cancel.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    cancel.Token.ThrowIfCancellationRequested();
                    ExpandPlaylist(item, playlist);
                }
                else
                {
                    Action<string> onLine = line => View.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (item.Stop == cancel) { item.Report(line); if (!item.Card.IsPlaylist) item.Card.Refresh(); }
                    }));
                    path = await Task.Factory.StartNew(
                        () => new Downloader().Run(item.Url, item.Folder, item.Audio, item.Quality, onLine, cancel.Token, item.Prefix),
                        cancel.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { error = e.Message; }
            item.End(path, error);
            if (item.InspectPlaylist && item.State == "Failed") item.Card.Name = "No se pudo leer la lista";
            item.Card.Refresh();
            active.Remove(item);
            if (!closing) Dispatch();
            else if (active.Count == 0) View.Close();
        }

        private void OnRowAction(object sender, RoutedEventArgs e)
        {
            var button = e.OriginalSource as Button;
            if (button == null) return;
            var group = button.DataContext as QueueCard;
            if (group != null && (button.Name == "CancelCard" || button.Name == "RetryCard"))
            {
                e.Handled = true;
                foreach (var track in group.Tracks.ToArray())
                    if (button.Name == "CancelCard") CancelItem(track);
                    else if (track.State == "Canceled" || track.State == "Failed") Enqueue(track);
                Dispatch();
                return;
            }
            var item = button.DataContext as Item;
            if (item == null) return;
            e.Handled = true;
            if (item.State == "Done") Explore(item.FilePath, true);
            else if (item.Finished) Enqueue(item);
            else CancelItem(item);
            Dispatch();
        }

        private void CancelItem(Item item)
        {
            if (item.Finished) return;
            if (item.State == "Queued")
            {
                if (item.InspectPlaylist) lookups.Remove(item);
                else pending.Remove(item);
            }
            item.Cancel();
            if (item.InspectPlaylist) item.Card.Name = "Lista cancelada";
            item.Card.Refresh();
        }

        private void CancelAll()
        {
            pump.Stop();
            foreach (var item in pending.Concat(lookups).Concat(active).ToArray()) CancelItem(item);
            UpdateQueue();
        }

        private void ClearDone()
        {
            foreach (var group in cards.Where(c => c.Tracks.All(i => i.Finished)).ToArray())
            {
                foreach (var item in group.Tracks) items.Remove(item);
                cards.Remove(group);
            }
            UpdateQueue();
        }

        private void UpdateQueue()
        {
            int waiting = pending.Count + lookups.Count;
            int working = waiting + active.Count;
            list.Visibility = cards.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("Empty").Visibility = cards.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            Find<TextBlock>("Count").Text = cards.Count.ToString();
            int downloads = active.Count(i => !i.InspectPlaylist), reading = active.Count - downloads;
            string summary = "";
            if (working > 0)
            {
                summary = downloads + "/" + ParallelLimit + " en curso";
                if (waiting > 0) summary += "  ·  " + waiting + " en espera";
                if (reading > 0) summary += "  ·  " + reading + " leyendo";
            }
            else if (items.Count > 0)
            {
                int completed = items.Count(i => i.State == "Done");
                int errors = items.Count(i => i.State == "Failed");
                summary = completed + (completed == 1 ? " completada" : " completadas");
                if (errors > 0) summary += "  ·  " + errors + (errors == 1 ? " error" : " errores");
                else if (completed == 0) summary = "Canceladas";
            }
            Find<TextBlock>("Summary").Text = summary;
            Find<Button>("CancelAll").Visibility = working > 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("ClearDone").Visibility = cards.Any(c => c.Tracks.All(i => i.Finished)) ? Visibility.Visible : Visibility.Collapsed;
            UpdateAction();
        }

        private void UpdateAction()
        {
            int n = Tokens().Where(IsUrl).Distinct(StringComparer.Ordinal).Count();
            bool busy = active.Count + pending.Count + lookups.Count > 0;
            Find<Button>("Download").IsEnabled = n > 0 && !closing;
            Find<TextBlock>("ActionText").Text = busy ? (n > 1 ? "Añadir " + n + " a la cola" : "Añadir a la cola")
                : (n > 1 ? "Descargar (" + n + ")" : "Descargar");
        }

        private void LayoutCards()
        {
            double available = Math.Max(280, list.ActualWidth - 22);
            int columns = available >= 920 ? 2 : 1;
            list.Tag = Math.Floor(available / columns);
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (closing) { e.Cancel = active.Count != 0; return; }
            if (active.Count + pending.Count + lookups.Count > 0)
            {
                if (MessageBox.Show(View, "¿Cancelar las descargas pendientes y cerrar Brisa?", "Brisa",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                { e.Cancel = true; return; }
                closing = true;
                View.IsEnabled = false;
                CancelAll();
                e.Cancel = active.Count != 0;
            }
            SaveSettings();
        }

        private void LoadSettings()
        {
            try
            {
                string file = File.Exists(settings) ? settings :
                    Path.Combine(Path.GetDirectoryName(settings), "preferencias.txt");
                if (!File.Exists(file)) return;
                string[] saved = File.ReadAllLines(file);
                if (saved.Length != 5) return;
                if (Directory.Exists(saved[0]) && Path.IsPathRooted(saved[0])) folder = saved[0];
                int i;
                if (file == settings && Int32.TryParse(saved[1], out i) && i >= 0 && i < Limits.Length) parallel.SelectedIndex = i;
                if (Int32.TryParse(saved[2], out i) && i >= 0 && i < Heights.Length) videoIndex = i;
                if (Int32.TryParse(saved[3], out i) && i >= 0 && i < Bitrates.Length) audioIndex = i;
                audio.IsChecked = saved[4] == "MP3";
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private void SaveSettings()
        {
            if (settings == null) return;
            bool mp3 = audio.IsChecked == true;
            if (mp3) audioIndex = quality.SelectedIndex;
            else videoIndex = quality.SelectedIndex;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settings));
                File.WriteAllLines(settings, new[] { folder, parallel.SelectedIndex.ToString(),
                    videoIndex.ToString(), audioIndex.ToString(), mp3 ? "MP3" : "MP4" });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
