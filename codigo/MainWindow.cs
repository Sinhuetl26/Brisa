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
    internal sealed partial class MainWindow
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
        private bool closing, preparing, dark, refreshingUi;
        private bool toolsReady = true;
        private readonly UiOptions ui;
        public Window View { get; private set; }

        [STAThread]
        public static void Main()
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentCulture;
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

        public MainWindow(string testFolder = null, string storage = null)
        {
            ui = testFolder == null ? UiOptions.Load() : new UiOptions { Language = L.Language, Theme = "light" };
            L.Language = ui.Language;
            using (var stream = Resource("Main.xaml"))
            using (var reader = new StreamReader(stream))
                View = (Window)XamlReader.Parse(L.Xaml(Theme.Xaml(reader.ReadToEnd())));
            L.Apply(View.Resources);
            Theme.Apply(View.Resources, ui.Theme);
            toolsReady = testFolder != null || !Bootstrap.NeedsTools();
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
            list.Tag = 680.0;
            list.SizeChanged += delegate { LayoutCards(); };
            parallel.ItemsSource = ParallelOptions();
            parallel.SelectedIndex = 9;
            list.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnRowAction));
            if (testFolder == null)
            {
                settings = Path.Combine(Bootstrap.Data, "preferencias-mosaico.txt");
                folder = Folders.Downloads();
                LoadSettings();
            }
            else folder = testFolder;
            SetDestination(folder);
            SetQuality();
            pump.Tick += delegate { Dispatch(); };
            parallel.SelectionChanged += delegate { if (!refreshingUi) Dispatch(); };
            audio.Checked += delegate { videoIndex = quality.SelectedIndex; SetQuality(); };
            audio.Unchecked += delegate { audioIndex = quality.SelectedIndex; SetQuality(); };
            links.TextChanged += delegate { UpdateInput(); };
            links.GotKeyboardFocus += delegate { Find<Border>("InputFrame").SetResourceReference(Border.BorderBrushProperty, "Brisa_theme_focus"); };
            links.LostKeyboardFocus += delegate { Find<Border>("InputFrame").SetResourceReference(Border.BorderBrushProperty, "Line"); };
            Find<Border>("InputFrame").MouseLeftButtonDown += delegate { links.Focus(); };
            View.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    e.Handled = true;
                    if (classic || composing) Submit(); else if (Find<Button>("BatchAction").IsEnabled) ActOnBatch();
                }
            };
            Click("Paste", Paste);
            Click("Settings", delegate { Configure(false); });
            Click("PrepareTools", async delegate { await PrepareTools(); });
            Click("ClearLinks", delegate { links.Clear(); links.Focus(); });
            Click("Choose", ChooseFolder);
            Click("OpenFolder", delegate { Explore(folder, false); });
            Click("Download", Submit);
            Click("CancelAll", CancelAll);
            Click("ClearDone", ClearDone);
            Click("StartPreviewSelection", StartAllPreviews);
            Click("Minimize", delegate { View.WindowState = WindowState.Minimized; });
            Click("Maximize", delegate {
                View.WindowState = View.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            });
            Click("Exit", View.Close);
            View.StateChanged += delegate
            {
                bool large = View.WindowState == WindowState.Maximized;
                Find<Button>("Maximize").Content = large ? "\uE923" : "\uE922";
                Find<Button>("Maximize").ToolTip = large ? L.T("Restaurar") : L.T("Maximizar");
                ((Grid)View.Content).Margin = large ? new Thickness(7) : new Thickness(0);
            };
            View.SizeChanged += delegate
            {
                ResizeComposer();
            };
            View.Closing += OnClosing;
            UpdateAction();
            if (testFolder == null) View.Loaded += InitializeRelease;
            ApplyUi();
            SetupQueue(testFolder == null ? Path.Combine(Bootstrap.Data, "queue-v2") : storage);
            SetupBatchPanel();
        }

        private static string[] ParallelOptions()
        {
            return Limits.Select(n => n == 10 ? L.T("Equilibrado · 10") :
                n == 25 ? L.T("Máximo · 25") : n.ToString(CultureInfo.CurrentCulture)).ToArray();
        }

        private void ApplyUi()
        {
            L.Language = ui.Language;
            dark = Theme.IsDark(ui.Theme);
            Theme.Apply(View.Resources, ui.Theme);
            L.Apply(View.Resources);
            Find<Grid>("Scenery").Opacity = dark ? 0.18 : 0.55;
            refreshingUi = true;
            int i = parallel.SelectedIndex < 0 ? 9 : parallel.SelectedIndex;
            parallel.ItemsSource = ParallelOptions();
            parallel.SelectedIndex = i;
            refreshingUi = false;
            SetQuality();
            SetDestination(folder);
            foreach (var item in items) item.Refresh();
            foreach (var card in cards) card.Refresh();
            UpdateQueue();
        }

        private bool Configure(bool first)
        {
            try
            {
                bool installed = Bootstrap.IsInstalled();
                bool offerInstall = !installed;
                // Old preferences can still say "installed" after the user
                // removes the per-user copy. Never reinstall without consent.
                ui.Installed = installed;
                ui.Parallel = ParallelLimit;
#if REVISION
                offerInstall = false;
#endif
                if (!new Preferences(View, ui, first, offerInstall).Show(ui)) return false;
                if (offerInstall && ui.Installed) Bootstrap.InstallForUser();
                parallel.SelectedIndex = ui.Parallel - 1;
                ui.Save();
                ApplyUi();

                return true;
            }
            catch (Exception error)
            {
                MessageBox.Show(View, L.T(error.Message), "Brisa", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        internal static bool NeedsInstallChoice(UiOptions options, bool installed)
        {
            return !options.Configured || (options.Installed && !installed);
        }

        private async void InitializeRelease(object sender, RoutedEventArgs args)
        {
            View.Loaded -= InitializeRelease;
#if !REVISION
            if (NeedsInstallChoice(ui, Bootstrap.IsInstalled()) && !Configure(true)) { View.Close(); return; }
#endif
            var watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            watch.Tick += delegate
            {
                if (ui.Theme == "system" && dark != Theme.IsDark("system"))
                {
                    dark = Theme.IsDark("system");
                    Theme.Apply(View.Resources, ui.Theme);
                    Find<Grid>("Scenery").Opacity = dark ? 0.18 : 0.55;
                }
            };
            View.Closed += delegate { watch.Stop(); };
            watch.Start();
#if !REVISION
            if (Bootstrap.NeedsTools()) await PrepareTools();
#else
            if (Bootstrap.NeedsTools()) Notice(L.T("No se pudieron preparar los componentes."));
            await Task.FromResult(0);
#endif
        }

        private async Task PrepareTools()
        {
            if (preparing) return;
            preparing = true;
            toolsReady = false;
            UpdateAction();
            Find<Button>("PrepareTools").Visibility = Visibility.Collapsed;
            var progress = new Progress<string>(message => Notice(message));
            try
            {
                Notice(L.T("Preparando componentes…"));
                await Task.Run(() => Bootstrap.Prepare((name, n) =>
                    ((IProgress<string>)progress).Report(L.T("Preparando componentes…") + " " + name + " · " + n + "%")));
                toolsReady = !Bootstrap.NeedsTools();
                if (!toolsReady) throw new IOException(L.T("No se pudieron preparar los componentes."));
                Notice(null);
            }
            catch (Exception error)
            {
                Notice(L.T("No se pudieron preparar los componentes.") + " " + L.T(error.GetBaseException().Message));
                Find<Button>("PrepareTools").Visibility = Visibility.Visible;
            }
            finally { preparing = false; UpdateAction(); }
        }

        private void SetQuality()
        {
            bool mp3 = audio.IsChecked == true;
            quality.ItemsSource = mp3 ? Bitrates.Select(n => n + " kbps").ToArray()
                : Heights.Select(n => n == 0 ? L.T("Mejor disponible") : L.T("Hasta {0}p", n)).ToArray();
            quality.SelectedIndex = mp3 ? audioIndex : videoIndex;
        }

        private void SetDestination(string path)
        {
            folder = path;
            var label = Find<TextBlock>("Destination");
            label.Text = folder;
            label.ToolTip = L.T("Guardar en {0}", folder);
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
                else if (!File.Exists(path)) { Notice(L.T("El archivo ya no está en esa carpeta.")); return; }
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
                if (text == "") { Notice(L.T("Copia uno o varios enlaces para pegarlos aquí.")); return; }
                links.AppendText((String.IsNullOrWhiteSpace(links.Text) ? "" : Environment.NewLine) + text);
                links.CaretIndex = links.Text.Length;
                links.ScrollToEnd();
                links.Focus();
            }
            catch (System.Runtime.InteropServices.ExternalException) { Notice(L.T("No se pudo leer el portapapeles. Inténtalo de nuevo.")); }
        }

        private static bool IsUrl(string text)
        {
            Uri uri;
            return Uri.TryCreate(text, UriKind.Absolute, out uri) && !String.IsNullOrEmpty(uri.Host) && String.IsNullOrEmpty(uri.UserInfo) &&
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
            int repeats = Tokens().Count(IsUrl) - n;
            Find<TextBlock>("LinkCount").Text = n == 0 ? "" : (n == 1 ? L.T("1 detectado") : L.T("{0} enlaces", n)) + (repeats == 0 ? "" : " · " + (repeats == 1 ? L.T("1 repetido") : L.T("{0} repetidos", repeats)));
        }

        private void Notice(string message)
        {
            var notice = Find<TextBlock>("Notice");
            notice.Text = message ?? "";
            notice.Visibility = String.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Submit()
        {
            if (!toolsReady || preparing) return;
            string missing = Downloader.MissingTools();
            if (missing != null) { Notice(missing); return; }
            var tokens = Tokens();
            var urls = tokens.Where(IsUrl).Distinct(StringComparer.Ordinal).ToArray();
            if (urls.Length == 0)
            {
                Notice(L.T("Pega al menos un enlace que empiece por https:// o http://."));
                links.Focus();
                return;
            }
            bool mp3 = audio.IsChecked == true;
            int q = (mp3 ? Bitrates : Heights)[quality.SelectedIndex];
            if (resumeNeeded) HoldRestored();
            batchId = cards.Select(c => c.Batch).DefaultIfEmpty(0).Max() + 1;
            composing = false;
            origin = null; filter = "all";
            foreach (string url in urls)
            {
                bool inspect = Downloader.ShouldInspect(url);
                var group = new QueueCard(url, inspect) { Batch = batchId };
                var item = new Item(url, folder, mp3, q) { InspectPlaylist = inspect, Card = group };
                group.Tracks.Add(item);

                cards.Add(group);
                group.PropertyChanged += (s, e) => { if (e.PropertyName == "Expanded") ScheduleQueueSave(); };
                items.Add(item);
                if (inspect) Enqueue(item); else PrepareDirectPreview(item);
            }
            links.Clear();
            if (tokens.Any(s => !IsUrl(s))) Notice(L.T("Se añadió lo válido y se omitió el texto que no era un enlace."));
            Dispatch();
        }

        private void Enqueue(Item item)
        {
            item.SetDispatched(true);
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
            if (resumeNeeded) { UpdateQueue(); return; }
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
            while (!resumeNeeded && pending.Count > 0 && downloads < limit && burst-- > 0)
            {
                var item = pending.First.Value;
                pending.RemoveFirst();
                if (!reservations.Acquire(item)) { item.Hold(); item.Selected = false; continue; }
                active.Add(item);
                downloads++;
                Run(item);
            }
            pump.IsEnabled = !resumeNeeded && pending.Count > 0 && downloads < limit;
            UpdateQueue();
        }

        private void ExpandPlaylist(Item marker, Playlist playlist)
        {
            string destination = playlist.CreateFolder(marker.Folder, items.Where(i => i != marker && !i.InspectPlaylist && i.Card != marker.Card).Select(i => i.Folder));
            var group = marker.Card;
            group.Name = String.IsNullOrWhiteSpace(playlist.Title) ? "Playlist" : playlist.Title;
            var tracks = new List<Item>();
            for (int i = 0; i < playlist.Links.Count; i++)
            {
                var track = new Item(playlist.Links[i], destination, marker.Audio, marker.Quality);
                track.SetPreviewTitle(playlist.Titles[i]);
                track.TrackIndex = playlist.Positions[i];
                track.TrackTotal = playlist.TrackTotal;
                track.Prefix = playlist.FilePrefix(i);
                track.Card = group;
                track.AsPreview(FindDownloaded(track.Url, track.Audio, track.Quality, marker.Folder, marker.Card.Source, track.Prefix));
                track.PropertyChanged += PreviewSelectionChanged;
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
                // Select before placing any tracks in the download queue.
            }

            group.Refresh();
        }

        private async void Run(Item item)
        {
            item.Start();
            item.Card.Refresh();
            var cancel = item.Stop;
            string path = null, error = null, raw = null;
            FailureKind kind = FailureKind.Other;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (attempt > 0)
                    {
                        int seconds = 1 << attempt;
                        item.Backoff(seconds);
                        await Task.Delay(seconds * 1000, cancel.Token);
                    }
                    cancel.Token.ThrowIfCancellationRequested();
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
                            () => new Downloader().Run(item.Url, item.Folder, item.Audio, item.Quality, onLine, cancel.Token, item.Prefix, item.TrackIndex, item.TrackTotal),
                            cancel.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                    }
                }
                catch (OperationCanceledException) { }
                catch (DownloadFailure e)
                {
                    if (e.Kind == FailureKind.Transient && attempt < 2 && !item.AccessRetried)
                        continue;
                    error = e.Message; raw = e.Raw; kind = e.Kind;
                }
                catch (Exception e)
                {
                    error = raw = e.Message;
                    if (e is UnauthorizedAccessException || e is IOException)
                    {
                        kind = FailureKind.Local;
                        int code = e.HResult & 65535;
                        if (code == 112 || code == 39) error = L.T("No hay espacio en el disco");
                        if (e is UnauthorizedAccessException) error = L.T("Permiso denegado");
                    }
                }
                break;
            }
            item.End(path, error, kind, raw);
            RecordDownload(item, path);
            if (item.InspectPlaylist && item.State == "Failed") item.Card.Name = "No se pudo leer la lista";
            item.Card.Refresh();
            active.Remove(item);
            if (!item.InspectPlaylist) reservations.Release(item);
            if (stopping.Remove(item) && path == null && items.Contains(item)) { item.Hold(); item.Selected = true; }
            if (!closing) Dispatch();
            else if (active.Count == 0) View.Close();
        }

        private void OnRowAction(object sender, RoutedEventArgs e)
        {
            var button = e.OriginalSource as Button;
            if (button == null) return;
            var group = button.DataContext as QueueCard;
            if (group != null)
            {
                if (button.Name == "RemoveCard") { e.Handled = true; RemoveCard(group); return; }
                if (button.Name != "CancelCard" && button.Name != "RetryCard" &&
                    button.Name != "StartCard" && button.Name != "ToggleSelection") return;
                e.Handled = true;
                if (button.Name == "StartCard") { StartSelected(group); return; }
                if (button.Name == "ToggleSelection")
                {
                    foreach (var track in group.Tracks.Where(i => i.State == "Preview")) track.Selected = true;
                    return;
                }
                foreach (var track in group.Tracks.ToArray())
                    if (button.Name == "CancelCard") CancelItem(track);
                    else if (track.State == "Failed" && track.Failure == FailureKind.Transient) Enqueue(track);
                Dispatch();
                return;
            }
            var item = button.DataContext as Item;
            if (item == null) return;
            if (button.Name == "RemoveTrack") { e.Handled = true; RemoveTrack(item); return; }
            if (button.Name == "Details") { ShowDetails(item); return; }
            if (button.Name != "Action") return;
            if (item.State == "Blocked" || item.State == "Missing") { ShowDetails(item); return; }
            e.Handled = true;
            if (item.State == "Done" || item.State == "Skipped")
            {
                if (!String.IsNullOrEmpty(item.FilePath)) Explore(item.FilePath, true);
            }
            else if (item.Finished)
            {
                if (item.State == "Failed" && !Batch.CanPick(item))
                {
                    UseCards(false);
                    batchId = item.Card.Batch;
                    composing = false;
                    ChangeFilter("all");
                    ShowDetails(item);
                    return;
                }
                Enqueue(item);
            }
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
            resumeNeeded = false;
            UpdateQueue();
        }

        private void ClearDone()
        {
            foreach (var group in cards.Where(c => c.Tracks.All(i => i.Finished && i.State != "Held" && i.State != "Missing" && i.State != "Blocked")).ToArray())
            {
                foreach (var item in group.Tracks) { item.PropertyChanged -= PreviewSelectionChanged; items.Remove(item); }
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
                summary = L.T("{0}/{1} en curso", downloads, ParallelLimit);
                if (waiting > 0) summary += "  ·  " + L.T("{0} en espera", waiting);
                if (reading > 0) summary += "  ·  " + L.T("{0} leyendo", reading);
            }
            else if (items.Count > 0)
            {
                int completed = items.Count(i => i.State == "Done");
                int errors = items.Count(i => i.State == "Failed");
                int canceled = items.Count(i => i.State == "Canceled");
                int skipped = items.Count(i => i.State == "Skipped");
                var counts = new List<string>();
                if (completed > 0) counts.Add(L.T(completed == 1 ? "{0} completada" : "{0} completadas", completed));
                if (errors > 0) counts.Add(L.T(errors == 1 ? "{0} error" : "{0} errores", errors));
                if (canceled > 0) counts.Add(L.T("{0} cancelados", canceled));
                if (skipped > 0) counts.Add(L.T("{0} omitidas", skipped));
                summary = String.Join("  ·  ", counts);
            }
            int previews = items.Count(i => i.State == "Preview");
            if (previews > 0) summary += (summary.Length == 0 ? "" : "  ·  ") + L.T("{0} en vista previa", previews);
            Find<TextBlock>("Summary").Text = summary;
            UpdatePreviewButton();
            Find<Button>("CancelAll").Visibility = working > 0 ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("ClearDone").Visibility = cards.Any(c => c.Tracks.All(i => i.Finished)) ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("ResumeQueue").Visibility = resumeNeeded && waiting > 0 ? Visibility.Visible : Visibility.Collapsed;
            ScheduleQueueSave();
            UpdateAction();
            RefreshBatch();
        }

        private void UpdateAction()
        {
            int n = Tokens().Where(IsUrl).Distinct(StringComparer.Ordinal).Count();
            Find<Button>("Download").IsEnabled = n > 0 && !closing && toolsReady && !preparing;
            Find<TextBlock>("ActionText").Text = L.T("Vista previa");
        }

        private void LayoutCards()
        {
            double available = Math.Max(280, list.ActualWidth - 22);
            int columns = available >= 920 ? 2 : 1;
            list.Tag = Math.Floor(available / columns);
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (preparing) { e.Cancel = true; return; } if (closing) { e.Cancel = active.Count != 0; return; }
            if (active.Count + pending.Count + lookups.Count > 0)
            {
                if (MessageBox.Show(View, L.T("¿Cerrar Brisa y guardar las descargas pendientes para retomarlas después?"), "Brisa",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                { e.Cancel = true; return; }
                foreach (var item in pending.Concat(lookups).Concat(active)) pauseAtExit.Add(item);
                SaveQueue();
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
