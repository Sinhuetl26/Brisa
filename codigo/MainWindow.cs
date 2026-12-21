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
        private static readonly int[] Limits = { 1, 2, 3, 4, 6, 8, 20 };
        private static readonly int[] Heights = { 0, 2160, 1440, 1080, 720, 480, 360 };
        private static readonly int[] Bitrates = { 320, 256, 192, 128 };
        private readonly ObservableCollection<Item> items = new ObservableCollection<Item>();
        private readonly LinkedList<Item> pending = new LinkedList<Item>();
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
            list.ItemsSource = items;
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRowAction));
            if (testFolder == null)
            {
                settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Brisa", "preferencias.txt");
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
                ((RowDefinition)View.FindName("HeaderRow")).Height = new GridLength(compact ? 94 : 132);
                Find<Border>("EmptyIcon").Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
                links.Height = compact ? 58 : 76;
                System.Windows.Shell.WindowChrome.GetWindowChrome(View).CaptionHeight = compact ? 82 : 104;
            };
            View.Closing += OnClosing;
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
            Find<TextBlock>("ActionText").Text = n > 1 ? "Descargar (" + n + ")" : "Descargar";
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
                var item = new Item(url, folder, mp3, q) { InspectPlaylist = Downloader.ShouldInspect(url) };
                items.Add(item);
                pending.AddLast(item);
            }
            links.Clear();
            if (tokens.Any(s => !IsUrl(s))) Notice("Se añadieron los enlaces válidos. Se omitió el texto que no era un enlace.");
            Dispatch();
            list.ScrollIntoView(items[items.Count - urls.Length]);
        }

        private void Dispatch()
        {
            int index = parallel.SelectedIndex;
            if (closing || index < 0) return;
            int limit = Limits[index];
            int burst = 4;
            while (pending.Count > 0 && active.Count < limit && burst-- > 0)
            {
                Item item = pending.First.Value;
                if (!CanStart(item)) break;
                pending.RemoveFirst();
                active.Add(item);
                Run(item);
            }
            pump.IsEnabled = pending.Count > 0 && active.Count < limit && CanStart(pending.First.Value);
            UpdateQueue();
        }

        private bool CanStart(Item item)
        {
            if (active.Count == 0) return true;
            if (item.InspectPlaylist || active.Any(a => a.InspectPlaylist)) return false;
            return active.All(a => Object.ReferenceEquals(a.Batch, item.Batch));
        }

        private void ExpandPlaylist(Item marker, Playlist playlist)
        {
            string destination = playlist.CreateFolder(marker.Folder);
            int width = Math.Max(2, playlist.Links.Count.ToString(CultureInfo.InvariantCulture).Length);
            string title = String.IsNullOrWhiteSpace(playlist.Title) ? "Playlist" : playlist.Title;
            int index = items.IndexOf(marker);
            var tracks = new List<Item>();
            object batch = null;
            int batches = (playlist.Links.Count + 19) / 20;
            for (int i = 0; i < playlist.Links.Count; i++)
            {
                if (i % 20 == 0) batch = new object();
                var track = new Item(playlist.Links[i], destination, marker.Audio, marker.Quality);
                track.TrackIndex = i + 1;
                track.Prefix = track.TrackIndex.ToString("D" + width, CultureInfo.InvariantCulture) + " - ";
                track.Batch = batch;
                track.BatchLabel = "Lote " + (i / 20 + 1) + " de " + batches;
                track.AlbumTitle = title;
                tracks.Add(track);
            }
            items.RemoveAt(index);
            for (int i = tracks.Count - 1; i >= 0; i--) pending.AddFirst(tracks[i]);
            foreach (var track in tracks) items.Insert(index++, track);
        }

        private async void Run(Item item)
        {
            item.Start();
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
                        if (item.Stop == cancel) item.Report(line);
                    }));
                    path = await Task.Factory.StartNew(
                        () => new Downloader().Run(item.Url, item.Folder, item.Audio, item.Quality, onLine, cancel.Token, item.Prefix),
                        cancel.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { error = e.Message; }
            item.End(path, error);
            active.Remove(item);
            if (!closing) Dispatch();
            else if (active.Count == 0) View.Close();
        }

        private void OnRowAction(object sender, RoutedEventArgs e)
        {
            var button = e.OriginalSource as Button;
            var item = button == null ? null : button.DataContext as Item;
            if (item == null) return;
            if (item.State == "Done") Explore(item.FilePath, true);
            else if (item.Finished)
            {
                item.Enqueue();
                pending.AddLast(item);
            }
            else
            {
                if (item.State == "Queued") pending.Remove(item);
                item.Cancel();
            }
            Dispatch();
        }

        private void CancelAll()
        {
            pump.Stop();
            foreach (var item in pending) item.Cancel();
            pending.Clear();
            foreach (var item in active.ToArray()) item.Cancel();
            UpdateQueue();
        }

        private void ClearDone()
        {
            if (active.Count + pending.Count == 0) items.Clear();
            else
                for (int i = items.Count - 1; i >= 0; i--)
                    if (items[i].Finished) items.RemoveAt(i);
            UpdateQueue();
        }

        private void UpdateQueue()
        {
            int working = pending.Count + active.Count;
            list.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<StackPanel>("Empty").Visibility = items.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            Find<TextBlock>("Count").Text = items.Count.ToString();
            string summary = "";
            if (working > 0)
            {
                summary = active.Count + " en curso";
                if (pending.Count > 0) summary += "  ·  " + pending.Count + " en espera";
            }
            else if (items.Count > 0)
            {
                int completed = items.Count(i => i.State == "Done");
                int errors = items.Count(i => i.State == "Failed");
                summary = completed + (completed == 1 ? " completada" : " completadas");
                if (errors > 0) summary += "  ·  " + errors + (errors == 1 ? " error" : " errores");
                else if (completed == 0) summary = "Canceladas";
            }
            Item current = active.FirstOrDefault(i => i.Batch != null);
            Find<Border>("AlbumBar").Visibility = current == null ? Visibility.Collapsed : Visibility.Visible;
            Find<TextBlock>("AlbumLabel").Text = current == null ? "" : current.AlbumTitle;
            Find<TextBlock>("BatchLabel").Text = current == null ? "" : current.BatchLabel;
            if (active.Any(i => i.InspectPlaylist)) summary = "Leyendo lista…  ·  " + summary;

            Find<TextBlock>("Summary").Text = summary;
            Find<Button>("CancelAll").Visibility = working > 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("ClearDone").Visibility = items.Count > working ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (closing) { e.Cancel = active.Count != 0; return; }
            if (active.Count + pending.Count > 0)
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
                if (!File.Exists(settings)) return;
                string[] saved = File.ReadAllLines(settings);
                if (saved.Length != 5) return;
                if (Directory.Exists(saved[0]) && Path.IsPathRooted(saved[0])) folder = saved[0];
                int i;
                if (Int32.TryParse(saved[1], out i) && i >= 0 && i < Limits.Length) parallel.SelectedIndex = i;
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
